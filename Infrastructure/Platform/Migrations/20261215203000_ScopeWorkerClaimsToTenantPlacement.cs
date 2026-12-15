using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <summary>
/// Task 07: background workers claim rows only for tenants whose active primary placement is the database
/// being polled. Adds scoped overloads (trailing <c>p_only_tenants</c>/<c>p_except_tenants</c>) of every
/// ingestion, analytics and derived-media claim or sweep function, plus a control-database listing of
/// placements outside the control database. The unscoped originals are left unchanged so that a worker
/// built before this migration keeps working during a rolling deploy; no table or model changes.
/// </summary>
public partial class ScopeWorkerClaimsToTenantPlacement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
                CREATE OR REPLACE FUNCTION enterprise.worker_scope_allows(
                    p_tenant_id uuid,p_only_tenants uuid[],p_except_tenants uuid[])
                RETURNS boolean LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $fn$
                    SELECT (p_only_tenants IS NULL OR p_tenant_id = ANY(p_only_tenants))
                       AND (p_except_tenants IS NULL OR NOT (p_tenant_id = ANY(p_except_tenants)))
                $fn$;

                -- Same choice as enterprise.resolve_tenant_database_key, for every tenant placed outside the control database.
                CREATE OR REPLACE FUNCTION enterprise.list_dedicated_tenant_placements(p_control_key text)
                RETURNS TABLE(tenant_id uuid,database_key text)
                LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,enterprise AS $fn$
                    SELECT latest.tenant_id,latest.database_key FROM (
                        SELECT DISTINCT ON (p.tenant_id) p.tenant_id,p.database_key::text AS database_key
                        FROM enterprise.tenant_placements p
                        WHERE p.is_primary AND p.effective_to IS NULL AND p.effective_from<=statement_timestamp()
                        ORDER BY p.tenant_id,p.effective_from DESC) latest
                    WHERE lower(latest.database_key)<>lower(p_control_key)
                $fn$;

                CREATE OR REPLACE FUNCTION integrations.schedule_due_jobs(
                    p_now timestamptz,
                    p_batch_size integer,
                    p_maximum_attempts integer,
                    p_only_tenants uuid[],
                    p_except_tenants uuid[])
                RETURNS integer
                LANGUAGE plpgsql
                SECURITY DEFINER
                SET search_path = pg_catalog, integrations, public
                AS $function$
                DECLARE inserted_count integer;
                BEGIN
                    IF p_batch_size NOT BETWEEN 1 AND 1000 OR p_maximum_attempts NOT BETWEEN 1 AND 20 THEN
                        RAISE EXCEPTION 'Invalid ingestion scheduling limits.' USING ERRCODE = '22023';
                    END IF;
                    WITH due AS (
                        SELECT f.tenant_id, f.id AS feed_id, f.farm_id
                        FROM integrations.feeds f
                        JOIN integrations.connections c ON c.tenant_id = f.tenant_id AND c.id = f.connection_id
                        WHERE f.status = 1 AND c.status = 2 AND f.next_poll_at <= p_now
                          AND enterprise.worker_scope_allows(f.tenant_id, p_only_tenants, p_except_tenants)
                          AND NOT EXISTS (
                              SELECT 1 FROM integrations.ingestion_jobs j
                              WHERE j.tenant_id = f.tenant_id AND j.feed_id = f.id AND j.status IN (1,2,4))
                        ORDER BY f.next_poll_at, f.id
                        FOR UPDATE OF f SKIP LOCKED
                        LIMIT p_batch_size
                    )
                    INSERT INTO integrations.ingestion_jobs (
                        id, feed_id, farm_id, kind, idempotency_key, status, requested_at, requested_by,
                        available_at, attempts, maximum_attempts, tenant_id, created_at_utc, updated_at_utc, version)
                    SELECT pg_catalog.gen_random_uuid(), feed_id, farm_id, 1,
                           'scheduled:' || feed_id::text || ':' || extract(epoch FROM date_trunc('minute', p_now))::bigint,
                           1, p_now, 'provider-ingestion-worker', p_now, 0, p_maximum_attempts,
                           tenant_id, p_now, p_now, 1
                    FROM due
                    ON CONFLICT (tenant_id, feed_id, idempotency_key) DO NOTHING;
                    GET DIAGNOSTICS inserted_count = ROW_COUNT;
                    RETURN inserted_count;
                END
                $function$;

                CREATE OR REPLACE FUNCTION integrations.claim_scheduled_job(
                    p_lease_id uuid,
                    p_lock_seconds integer,
                    p_now timestamptz,
                    p_only_tenants uuid[],
                    p_except_tenants uuid[])
                RETURNS TABLE(tenant_id uuid, job_id uuid, lease_id uuid)
                LANGUAGE plpgsql
                SECURITY DEFINER
                SET search_path = pg_catalog, integrations, public
                AS $function$
                BEGIN
                    IF p_lease_id IS NULL OR p_lock_seconds NOT BETWEEN 10 AND 3600 THEN
                        RAISE EXCEPTION 'Invalid ingestion lease.' USING ERRCODE = '22023';
                    END IF;
                    RETURN QUERY
                    WITH candidate AS (
                        SELECT j.tenant_id, j.id
                        FROM integrations.ingestion_jobs j
                        JOIN integrations.feeds f ON f.tenant_id = j.tenant_id AND f.id = j.feed_id
                        JOIN integrations.connections c ON c.tenant_id = f.tenant_id AND c.id = f.connection_id
                        WHERE j.attempts < j.maximum_attempts
                          AND ((j.status IN (1,4) AND j.available_at <= p_now)
                               OR (j.status = 2 AND j.leased_until <= p_now))
                          AND f.status = 1 AND c.status = 2
                          AND enterprise.worker_scope_allows(j.tenant_id, p_only_tenants, p_except_tenants)
                        ORDER BY j.available_at, j.requested_at, j.id
                        FOR UPDATE OF j SKIP LOCKED
                        LIMIT 1
                    ), claimed AS (
                        UPDATE integrations.ingestion_jobs j
                        SET status = 2, lease_id = p_lease_id, last_claimed_at = p_now,
                            leased_until = p_now + make_interval(secs => p_lock_seconds), attempts = j.attempts + 1,
                            updated_at_utc = p_now, version = j.version + 1
                        FROM candidate x
                        WHERE j.tenant_id = x.tenant_id AND j.id = x.id
                        RETURNING j.tenant_id, j.id
                    )
                    SELECT claimed.tenant_id, claimed.id, p_lease_id FROM claimed;
                END
                $function$;

                CREATE OR REPLACE FUNCTION analytics.schedule_event_refreshes(p_now timestamptz,p_batch_size integer,
                    p_only_tenants uuid[],p_except_tenants uuid[])
                RETURNS integer LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,analytics,public AS $function$
                DECLARE request_record record; inserted_count integer:=0; period_finish date; period_begin date;
                DECLARE next_revision integer; new_run_id uuid;
                BEGIN
                    IF p_batch_size NOT BETWEEN 1 AND 1000 THEN RAISE EXCEPTION 'Invalid analytics refresh batch size.' USING ERRCODE='22023'; END IF;
                    PERFORM set_config('app.analytics_maintenance','on',true);
                    FOR request_record IN
                        SELECT q.*,s.lookback_days,s.currency,s.projection_version
                        FROM analytics.refresh_requests q
                        JOIN LATERAL (SELECT candidate.lookback_days,candidate.currency,candidate.projection_version
                            FROM analytics.projection_schedules candidate
                            WHERE candidate.tenant_id=q.tenant_id AND candidate.farm_id=q.farm_id AND candidate.is_active
                            ORDER BY candidate.next_run_at,candidate.id LIMIT 1) s ON true
                        WHERE q.status=1 AND q.available_at<=p_now
                          AND enterprise.worker_scope_allows(q.tenant_id, p_only_tenants, p_except_tenants)
                        ORDER BY q.available_at,q.id FOR UPDATE OF q SKIP LOCKED LIMIT p_batch_size
                    LOOP
                        period_finish:=(p_now AT TIME ZONE 'UTC')::date;
                        period_begin:=period_finish-(request_record.lookback_days-1);
                        SELECT coalesce(max(r.revision),0)+1 INTO next_revision FROM analytics.projection_runs r
                            WHERE r.tenant_id=request_record.tenant_id AND r.farm_id=request_record.farm_id
                              AND r.period_start=period_begin AND r.period_end=period_finish
                              AND r.projection_version=request_record.projection_version;
                        new_run_id:=gen_random_uuid();
                        INSERT INTO analytics.projection_runs(
                            id,farm_id,period_start,period_end,currency,projection_version,scheduled_for,requested_by,
                            revision,trigger_type,source_refresh_request_id,status,started_at,completed_at,fact_count,
                            data_quality_percent,error_code,error_message,superseded_at,superseded_by_run_id,
                            tenant_id,created_at_utc,updated_at_utc,version)
                        VALUES(new_run_id,request_record.farm_id,period_begin,period_finish,request_record.currency,
                            request_record.projection_version,p_now,'analytics-event:'||request_record.id::text,
                            next_revision,'event',request_record.id,1,NULL,NULL,0,NULL,NULL,NULL,NULL,NULL,
                            request_record.tenant_id,p_now,p_now,1);
                        UPDATE analytics.refresh_requests SET status=2,scheduled_run_id=new_run_id,processed_at=p_now,
                            updated_at_utc=p_now,version=version+1 WHERE id=request_record.id;
                        inserted_count:=inserted_count+1;
                    END LOOP;
                    PERFORM set_config('app.analytics_maintenance','off',true);
                    RETURN inserted_count;
                END $function$;

                CREATE OR REPLACE FUNCTION analytics.schedule_due_projections(p_now timestamptz,p_batch_size integer,
                    p_only_tenants uuid[],p_except_tenants uuid[])
                RETURNS integer LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,analytics,public AS $function$
                DECLARE schedule_record record; inserted_count integer:=0; period_finish date; period_begin date;
                DECLARE next_revision integer;
                BEGIN
                    IF p_batch_size NOT BETWEEN 1 AND 1000 THEN RAISE EXCEPTION 'Invalid analytics schedule batch size.' USING ERRCODE='22023'; END IF;
                    FOR schedule_record IN SELECT s.* FROM analytics.projection_schedules s
                        WHERE s.is_active AND s.next_run_at<=p_now
                          AND enterprise.worker_scope_allows(s.tenant_id, p_only_tenants, p_except_tenants) ORDER BY s.next_run_at,s.id
                        FOR UPDATE SKIP LOCKED LIMIT p_batch_size
                    LOOP
                        period_finish:=(p_now AT TIME ZONE 'UTC')::date-1;
                        period_begin:=period_finish-(schedule_record.lookback_days-1);
                        SELECT coalesce(max(r.revision),0)+1 INTO next_revision FROM analytics.projection_runs r
                            WHERE r.tenant_id=schedule_record.tenant_id AND r.farm_id=schedule_record.farm_id
                              AND r.period_start=period_begin AND r.period_end=period_finish
                              AND r.projection_version=schedule_record.projection_version;
                        INSERT INTO analytics.projection_runs(
                            id,farm_id,period_start,period_end,currency,projection_version,scheduled_for,requested_by,
                            revision,trigger_type,source_refresh_request_id,status,started_at,completed_at,fact_count,
                            data_quality_percent,error_code,error_message,superseded_at,superseded_by_run_id,
                            tenant_id,created_at_utc,updated_at_utc,version)
                        VALUES(gen_random_uuid(),schedule_record.farm_id,period_begin,period_finish,schedule_record.currency,
                            schedule_record.projection_version,p_now,'analytics-schedule:'||schedule_record.id::text,
                            next_revision,'scheduled',NULL,1,NULL,NULL,0,NULL,NULL,NULL,NULL,NULL,
                            schedule_record.tenant_id,p_now,p_now,1);
                        inserted_count:=inserted_count+1;
                        UPDATE analytics.projection_schedules SET last_scheduled_at=p_now,
                            next_run_at=CASE frequency WHEN 1 THEN greatest(next_run_at,p_now)+interval '1 day'
                                WHEN 2 THEN greatest(next_run_at,p_now)+interval '7 days'
                                ELSE greatest(next_run_at,p_now)+interval '1 month' END,
                            updated_at_utc=p_now,version=version+1 WHERE id=schedule_record.id;
                    END LOOP;
                    RETURN inserted_count;
                END $function$;

                CREATE OR REPLACE FUNCTION analytics.refresh_warehouse(p_now timestamptz,p_only_tenants uuid[],p_except_tenants uuid[])
                RETURNS integer LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,analytics,public AS $function$
                DECLARE refresh_id uuid:=gen_random_uuid(); aggregate_count integer; fact_count bigint;
                BEGIN
                    SELECT count(*) INTO fact_count FROM analytics.facts f JOIN analytics.projection_runs r
                        ON r.tenant_id=f.tenant_id AND r.id=f.projection_run_id WHERE r.status=3 AND r.superseded_at IS NULL AND enterprise.worker_scope_allows(f.tenant_id, p_only_tenants, p_except_tenants);
                    INSERT INTO analytics.farm_metric_rollups(
                        tenant_id,farm_id,period_end,metric_code,unit,value_kind,total,average,minimum,maximum,
                        data_quality_percent,grain_count,source_record_count,refreshed_at)
                    SELECT f.tenant_id,f.farm_id,f.period_end,f.metric_code,f.unit,f.value_kind,sum(f.value),avg(f.value),min(f.value),max(f.value),
                        avg(f.data_quality_percent),count(*)::integer,sum(f.source_record_count),p_now
                    FROM analytics.facts f JOIN analytics.projection_runs r
                        ON r.tenant_id=f.tenant_id AND r.id=f.projection_run_id
                    WHERE r.status=3 AND r.superseded_at IS NULL AND enterprise.worker_scope_allows(f.tenant_id, p_only_tenants, p_except_tenants)
                    GROUP BY f.tenant_id,f.farm_id,f.period_end,f.metric_code,f.unit,f.value_kind
                    ON CONFLICT (tenant_id,farm_id,period_end,metric_code,unit,value_kind) DO UPDATE SET
                        total=excluded.total,average=excluded.average,minimum=excluded.minimum,maximum=excluded.maximum,
                        data_quality_percent=excluded.data_quality_percent,grain_count=excluded.grain_count,
                        source_record_count=excluded.source_record_count,refreshed_at=excluded.refreshed_at;
                    GET DIAGNOSTICS aggregate_count=ROW_COUNT;
                    INSERT INTO analytics.warehouse_refresh_runs VALUES(refresh_id,p_now,clock_timestamp(),fact_count,aggregate_count,'Succeeded',NULL);
                    RETURN aggregate_count;
                EXCEPTION WHEN OTHERS THEN
                    INSERT INTO analytics.warehouse_refresh_runs VALUES(refresh_id,p_now,clock_timestamp(),0,0,'Failed',left(SQLERRM,2000)); RAISE;
                END $function$;

                CREATE OR REPLACE FUNCTION analytics.claim_projection(
                    p_lease_id uuid,p_lock_seconds integer,p_maximum_attempts integer,p_now timestamptz,
                    p_only_tenants uuid[],p_except_tenants uuid[])
                RETURNS TABLE(claimed_tenant_id uuid,claimed_run_id uuid,claimed_lease_id uuid,claimed_attempt integer)
                LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,analytics AS $function$
                #variable_conflict use_column
                BEGIN
                    IF p_lease_id IS NULL OR p_lock_seconds NOT BETWEEN 30 AND 7200 OR p_maximum_attempts NOT BETWEEN 1 AND 20 THEN
                        RAISE EXCEPTION 'Invalid analytics projection lease.' USING ERRCODE='22023'; END IF;
                    RETURN QUERY WITH candidate AS (
                        SELECT r.tenant_id,r.id FROM analytics.projection_runs r
                        LEFT JOIN analytics.projection_execution e ON e.tenant_id=r.tenant_id AND e.run_id=r.id
                        WHERE ((r.status=1 AND r.scheduled_for<=p_now) OR (r.status=2 AND e.leased_until<=p_now))
                          AND coalesce(e.attempt,0)<p_maximum_attempts
                          AND enterprise.worker_scope_allows(r.tenant_id, p_only_tenants, p_except_tenants)
                        ORDER BY r.scheduled_for,r.id FOR UPDATE OF r SKIP LOCKED LIMIT 1
                    ), claimed_run AS (
                        UPDATE analytics.projection_runs r SET status=2,started_at=coalesce(r.started_at,p_now),
                            completed_at=NULL,error_code=NULL,error_message=NULL,updated_at_utc=p_now,version=r.version+1
                        FROM candidate c WHERE r.tenant_id=c.tenant_id AND r.id=c.id RETURNING r.tenant_id,r.id
                    ), claimed_execution AS (
                        INSERT INTO analytics.projection_execution(
                            tenant_id,run_id,lease_id,attempt,leased_until,last_claimed_at,completed_at,last_error,created_at,updated_at)
                        SELECT c.tenant_id,c.id,p_lease_id,1,p_now+make_interval(secs=>p_lock_seconds),p_now,NULL,NULL,p_now,p_now
                        FROM claimed_run c ON CONFLICT (tenant_id,run_id) DO UPDATE SET
                            lease_id=p_lease_id,attempt=analytics.projection_execution.attempt+1,
                            leased_until=p_now+make_interval(secs=>p_lock_seconds),last_claimed_at=p_now,
                            completed_at=NULL,last_error=NULL,updated_at=p_now
                        RETURNING analytics.projection_execution.tenant_id,analytics.projection_execution.run_id,
                            analytics.projection_execution.lease_id,analytics.projection_execution.attempt)
                    SELECT c.tenant_id,c.run_id,c.lease_id,c.attempt FROM claimed_execution c;
                END $function$;

                CREATE OR REPLACE FUNCTION analytics.run_due_retention(p_now timestamptz,p_batch_size integer,
                    p_only_tenants uuid[],p_except_tenants uuid[])
                RETURNS integer LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,analytics,connected,public AS $function$
                DECLARE policy_record record; completed integer:=0; sensor_deleted bigint; telemetry_deleted bigint; projection_deleted bigint;
                DECLARE sensor_cutoff timestamptz; telemetry_cutoff timestamptz; projection_cutoff timestamptz; run_id uuid;
                BEGIN
                    IF p_batch_size NOT BETWEEN 1 AND 100 THEN RAISE EXCEPTION 'Invalid retention batch size.' USING ERRCODE='22023'; END IF;
                    PERFORM set_config('app.analytics_retention','on',true);
                    FOR policy_record IN SELECT p.* FROM analytics.retention_policies p
                        WHERE p.is_active AND p.next_run_at<=p_now
                          AND enterprise.worker_scope_allows(p.tenant_id, p_only_tenants, p_except_tenants) ORDER BY p.next_run_at,p.id
                        FOR UPDATE SKIP LOCKED LIMIT p_batch_size
                    LOOP
                        run_id:=pg_catalog.gen_random_uuid();
                        sensor_cutoff:=p_now-make_interval(days=>policy_record.raw_sensor_days);
                        telemetry_cutoff:=p_now-make_interval(days=>policy_record.raw_telemetry_days);
                        projection_cutoff:=p_now-make_interval(days=>policy_record.failed_projection_days);

                        INSERT INTO analytics.sensor_daily_rollups(
                            tenant_id,farm_id,device_id,channel_id,metric_code,unit,observed_on,reading_count,value_sum,
                            minimum,maximum,quality_percent,last_observed_at,refreshed_at)
                        SELECT tenant_id,farm_id,device_id,channel_id,metric_code,unit,(observed_at AT TIME ZONE 'UTC')::date,
                            count(*),sum(value),min(value),max(value),100.0*count(*) FILTER(WHERE quality=1)/count(*),max(observed_at),p_now
                        FROM connected.sensor_readings WHERE tenant_id=policy_record.tenant_id AND observed_at<sensor_cutoff
                        GROUP BY tenant_id,farm_id,device_id,channel_id,metric_code,unit,(observed_at AT TIME ZONE 'UTC')::date
                        ON CONFLICT (tenant_id,device_id,channel_id,metric_code,unit,observed_on) DO UPDATE SET
                            reading_count=excluded.reading_count,value_sum=excluded.value_sum,minimum=excluded.minimum,
                            maximum=excluded.maximum,quality_percent=excluded.quality_percent,
                            last_observed_at=excluded.last_observed_at,refreshed_at=excluded.refreshed_at;
                        DELETE FROM connected.sensor_readings WHERE tenant_id=policy_record.tenant_id AND observed_at<sensor_cutoff;
                        GET DIAGNOSTICS sensor_deleted=ROW_COUNT;

                        INSERT INTO analytics.machinery_daily_rollups(
                            tenant_id,farm_id,equipment_id,observed_on,reading_count,maximum_engine_hours,
                            speed_sum,speed_sample_count,fuel_sum,fuel_sample_count,last_observed_at,refreshed_at)
                        SELECT tenant_id,farm_id,equipment_id,(observed_at AT TIME ZONE 'UTC')::date,count(*),max(engine_hours),
                            coalesce(sum(speed_kph),0),count(speed_kph),coalesce(sum(fuel_level_percent),0),count(fuel_level_percent),max(observed_at),p_now
                        FROM connected.machinery_telemetry WHERE tenant_id=policy_record.tenant_id AND observed_at<telemetry_cutoff
                        GROUP BY tenant_id,farm_id,equipment_id,(observed_at AT TIME ZONE 'UTC')::date
                        ON CONFLICT (tenant_id,equipment_id,observed_on) DO UPDATE SET
                            reading_count=excluded.reading_count,maximum_engine_hours=excluded.maximum_engine_hours,
                            speed_sum=excluded.speed_sum,speed_sample_count=excluded.speed_sample_count,
                            fuel_sum=excluded.fuel_sum,fuel_sample_count=excluded.fuel_sample_count,
                            last_observed_at=excluded.last_observed_at,refreshed_at=excluded.refreshed_at;
                        DELETE FROM connected.machinery_telemetry WHERE tenant_id=policy_record.tenant_id AND observed_at<telemetry_cutoff;
                        GET DIAGNOSTICS telemetry_deleted=ROW_COUNT;

                        DELETE FROM analytics.projection_execution e USING analytics.projection_runs r
                            WHERE e.tenant_id=r.tenant_id AND e.run_id=r.id AND r.tenant_id=policy_record.tenant_id
                              AND r.status IN (4,5) AND r.completed_at<projection_cutoff
                              AND NOT EXISTS(SELECT 1 FROM analytics.facts f WHERE f.tenant_id=r.tenant_id AND f.projection_run_id=r.id);
                        DELETE FROM analytics.projection_runs r WHERE r.tenant_id=policy_record.tenant_id
                            AND r.status IN (4,5) AND r.completed_at<projection_cutoff
                            AND NOT EXISTS(SELECT 1 FROM analytics.facts f WHERE f.tenant_id=r.tenant_id AND f.projection_run_id=r.id);
                        GET DIAGNOSTICS projection_deleted=ROW_COUNT;

                        INSERT INTO analytics.retention_runs VALUES(run_id,policy_record.tenant_id,policy_record.id,
                            sensor_cutoff,telemetry_cutoff,projection_cutoff,sensor_deleted,telemetry_deleted,projection_deleted,
                            p_now,clock_timestamp(),'Succeeded');
                        UPDATE analytics.retention_policies SET last_run_at=p_now,next_run_at=p_now+interval '1 day',
                            updated_at_utc=p_now,version=version+1 WHERE id=policy_record.id;
                        completed:=completed+1;
                    END LOOP;
                    PERFORM set_config('app.analytics_retention','off',true);
                    RETURN completed;
                END $function$;

                CREATE OR REPLACE FUNCTION connected.claim_derived_media(
                    p_lease_id uuid,p_lock_seconds integer,p_maximum_attempts integer,p_now timestamptz,
                    p_only_tenants uuid[],p_except_tenants uuid[])
                RETURNS TABLE(claimed_tenant_id uuid,claimed_asset_id uuid,claimed_lease_id uuid,
                    claimed_attempt integer,claimed_object_key character varying(1024))
                LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,connected AS $function$
                #variable_conflict use_column
                BEGIN
                    IF p_lease_id IS NULL OR p_lock_seconds NOT BETWEEN 30 AND 7200
                       OR p_maximum_attempts NOT BETWEEN 1 AND 20 THEN
                        RAISE EXCEPTION 'Invalid derived-media deletion lease.' USING ERRCODE='22023';
                    END IF;
                    RETURN QUERY WITH candidate AS (
                        SELECT a.id FROM connected.derived_media_assets a
                        WHERE NOT a.legal_hold AND a.deletion_attempts<p_maximum_attempts
                          AND (a.status=2 OR (a.status=4 AND coalesce(a.deletion_leased_until,'-infinity'::timestamptz)<=p_now))
                          AND (a.deletion_lease_id IS NULL OR a.deletion_leased_until<=p_now)
                          AND enterprise.worker_scope_allows(a.tenant_id, p_only_tenants, p_except_tenants)
                        ORDER BY a.generated_at,a.id FOR UPDATE SKIP LOCKED LIMIT 1
                    )
                    UPDATE connected.derived_media_assets a SET status=2,deletion_lease_id=p_lease_id,
                        deletion_leased_until=p_now+make_interval(secs=>p_lock_seconds),
                        deletion_attempts=a.deletion_attempts+1,last_deletion_error=NULL,
                        updated_at_utc=p_now,version=version+1
                    FROM candidate c WHERE a.id=c.id
                    RETURNING a.tenant_id,a.id,a.deletion_lease_id,a.deletion_attempts,a.object_key;
                END $function$;


                REVOKE ALL ON FUNCTION integrations.schedule_due_jobs(timestamptz,integer,integer,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION integrations.claim_scheduled_job(uuid,integer,timestamptz,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION analytics.schedule_event_refreshes(timestamptz,integer,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION analytics.schedule_due_projections(timestamptz,integer,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION analytics.refresh_warehouse(timestamptz,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION analytics.claim_projection(uuid,integer,integer,timestamptz,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION analytics.run_due_retention(timestamptz,integer,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION connected.claim_derived_media(uuid,integer,integer,timestamptz,uuid[],uuid[]) FROM PUBLIC;
                REVOKE ALL ON FUNCTION enterprise.list_dedicated_tenant_placements(text) FROM PUBLIC;
                REVOKE ALL ON FUNCTION enterprise.worker_scope_allows(uuid,uuid[],uuid[]) FROM PUBLIC;
                DO $grant$ BEGIN IF EXISTS(SELECT 1 FROM pg_roles WHERE rolname='murimios_app') THEN
                    GRANT EXECUTE ON FUNCTION integrations.schedule_due_jobs(timestamptz,integer,integer,uuid[],uuid[]),
                    integrations.claim_scheduled_job(uuid,integer,timestamptz,uuid[],uuid[]),
                    analytics.schedule_event_refreshes(timestamptz,integer,uuid[],uuid[]),
                    analytics.schedule_due_projections(timestamptz,integer,uuid[],uuid[]),
                    analytics.refresh_warehouse(timestamptz,uuid[],uuid[]),
                    analytics.claim_projection(uuid,integer,integer,timestamptz,uuid[],uuid[]),
                    analytics.run_due_retention(timestamptz,integer,uuid[],uuid[]),
                    connected.claim_derived_media(uuid,integer,integer,timestamptz,uuid[],uuid[]),
                    enterprise.list_dedicated_tenant_placements(text) TO murimios_app;
                END IF; END $grant$;
                """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
                DROP FUNCTION IF EXISTS enterprise.list_dedicated_tenant_placements(text);
                DROP FUNCTION IF EXISTS connected.claim_derived_media(uuid,integer,integer,timestamptz,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS analytics.run_due_retention(timestamptz,integer,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS analytics.claim_projection(uuid,integer,integer,timestamptz,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS analytics.refresh_warehouse(timestamptz,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS analytics.schedule_due_projections(timestamptz,integer,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS analytics.schedule_event_refreshes(timestamptz,integer,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS integrations.claim_scheduled_job(uuid,integer,timestamptz,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS integrations.schedule_due_jobs(timestamptz,integer,integer,uuid[],uuid[]);
                DROP FUNCTION IF EXISTS enterprise.worker_scope_allows(uuid,uuid[],uuid[]);
                """);
    }
}
