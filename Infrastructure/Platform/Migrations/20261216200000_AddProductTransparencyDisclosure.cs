using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <summary>
/// Task 15: retail transparency tokens for products. Tokens may now target a storage lot (3), a delivery (4)
/// or a livestock dispatch (6) as well as a harvest lot (2), and policies may disclose the livestock
/// attributes <c>species</c> and <c>dispatchedAt</c>. Adds three security-definer functions for
/// contracted-production (data grant) policies: the producer of a granted product, the product lineage
/// walked backwards inside the producer tenant, and the per-origin presentation the policy and grant allow.
/// No table or model changes.
/// </summary>
public partial class AddProductTransparencyDisclosure : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE retail.transparency_tokens DROP CONSTRAINT ck_transparency_token;
            ALTER TABLE retail.transparency_tokens ADD CONSTRAINT ck_transparency_token CHECK (status BETWEEN 1 AND 2 AND object_type IN (2,3,4,6) AND token_hash ~ '^[0-9a-f]{64}$' AND (expires_at IS NULL OR expires_at > issued_at));
            ALTER TABLE retail.disclosure_policies DROP CONSTRAINT ck_disclosure_policy;
            ALTER TABLE retail.disclosure_policies ADD CONSTRAINT ck_disclosure_policy CHECK (status BETWEEN 1 AND 3 AND policy_version > 0 AND cardinality(attributes) > 0 AND attributes <@ ARRAY['origin','crop','variety','lotCode','harvestedAt','quantity','quality','compliance','lineage','species','dispatchedAt']::text[]);

            CREATE OR REPLACE FUNCTION retail.granted_product_producer(p_grant_id uuid, p_object_type integer, p_object_id uuid)
            RETURNS uuid LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path=pg_catalog,retail,supply,traceability AS $fn$
                SELECT g.producer_tenant_id
                FROM supply.data_grants g
                JOIN supply.relationships r ON r.id=g.relationship_id AND r.status=2
                WHERE g.id=p_grant_id AND g.recipient_tenant_id=nullif(current_setting('app.tenant_id',true),'')::uuid
                  AND g.status=1 AND g.downstream_disclosure_allowed AND g.valid_from<=statement_timestamp()
                  AND (g.valid_to IS NULL OR g.valid_to>statement_timestamp())
                  AND 'harvest-lots'=ANY(g.entity_categories) AND 'traceability'=ANY(g.entity_categories)
                  AND ((p_object_type=3 AND EXISTS (SELECT 1 FROM traceability.storage_lots s WHERE s.tenant_id=g.producer_tenant_id AND s.id=p_object_id AND s.farm_id=ANY(g.farm_ids)))
                    OR (p_object_type=4 AND EXISTS (SELECT 1 FROM traceability.deliveries d WHERE d.tenant_id=g.producer_tenant_id AND d.id=p_object_id AND d.farm_id=ANY(g.farm_ids))))
                LIMIT 1
            $fn$;

            CREATE OR REPLACE FUNCTION retail.read_granted_product_lineage(p_grant_id uuid, p_object_type integer, p_object_id uuid)
            RETURNS TABLE(event_id uuid,from_type integer,from_id uuid,to_type integer,to_id uuid,relationship integer,from_quantity numeric,to_quantity numeric,unit text,depth integer)
            LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path=pg_catalog,retail,supply,traceability AS $fn$
                WITH RECURSIVE producer AS (
                    SELECT retail.granted_product_producer(p_grant_id,p_object_type,p_object_id) AS tenant_id
                ), graph AS (
                    SELECT l.event_id,l.from_type,l.from_id,l.to_type,l.to_id,l.relationship,1 AS depth,
                           ARRAY[l.to_type::text||':'||l.to_id::text,l.from_type::text||':'||l.from_id::text] AS visited
                    FROM producer p JOIN traceability.links l ON l.tenant_id=p.tenant_id AND l.to_type=p_object_type AND l.to_id=p_object_id
                    UNION ALL
                    SELECT l.event_id,l.from_type,l.from_id,l.to_type,l.to_id,l.relationship,graph.depth+1,
                           graph.visited||(l.from_type::text||':'||l.from_id::text)
                    FROM graph JOIN producer p ON true
                    JOIN traceability.links l ON l.tenant_id=p.tenant_id AND l.to_type=graph.from_type AND l.to_id=graph.from_id
                    WHERE graph.depth<25 AND NOT ((l.from_type::text||':'||l.from_id::text)=ANY(graph.visited))
                ), edges AS (
                    SELECT DISTINCT ON (event_id,from_type,from_id,to_type,to_id) event_id,from_type,from_id,to_type,to_id,relationship,depth
                    FROM graph ORDER BY event_id,from_type,from_id,to_type,to_id,depth
                )
                SELECT e.event_id,e.from_type,e.from_id,e.to_type,e.to_id,e.relationship,
                       (SELECT sum(o.quantity) FROM traceability.event_objects o, producer p WHERE o.tenant_id=p.tenant_id AND o.event_id=e.event_id AND o.object_type=e.from_type AND o.object_id=e.from_id AND o.role=2),
                       (SELECT sum(o.quantity) FROM traceability.event_objects o, producer p WHERE o.tenant_id=p.tenant_id AND o.event_id=e.event_id AND o.object_type=e.to_type AND o.object_id=e.to_id AND o.role=3),
                       (SELECT min(o.unit) FROM traceability.event_objects o, producer p WHERE o.tenant_id=p.tenant_id AND o.event_id=e.event_id AND o.quantity IS NOT NULL),
                       e.depth
                FROM edges e ORDER BY e.depth,e.event_id LIMIT 2000
            $fn$;

            CREATE OR REPLACE FUNCTION retail.resolve_granted_origin_presentation(p_token_hash text, p_harvest_lot_id uuid)
            RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER
            SET search_path=pg_catalog,retail,supply,production,farm,traceability,compliance AS $fn$
                WITH authorized AS (
                    SELECT p.attributes AS policy_attributes,g.attributes AS grant_attributes,g.entity_categories,g.producer_tenant_id,
                           h.id AS harvest_id,h.lot_code,h.quantity,h.unit,h.harvested_at,
                           z.crop,z.variety,s.farm_id,f.name AS farm_name,f.country_code
                    FROM retail.transparency_tokens t
                    JOIN retail.disclosure_policies p ON p.tenant_id=t.tenant_id AND p.id=t.policy_id
                    JOIN supply.data_grants g ON g.id=p.data_grant_id AND g.recipient_tenant_id=t.tenant_id
                    JOIN supply.relationships r ON r.id=g.relationship_id AND r.status=2
                    JOIN production.harvest_lots h ON h.tenant_id=g.producer_tenant_id AND h.id=p_harvest_lot_id
                    JOIN production.crop_zones z ON z.tenant_id=h.tenant_id AND z.id=h.crop_zone_id
                    JOIN production.seasons s ON s.tenant_id=z.tenant_id AND s.id=z.season_id
                    JOIN farm.farms f ON f.tenant_id=s.tenant_id AND f.id=s.farm_id
                    WHERE t.token_hash=lower(p_token_hash) AND t.status=1 AND p.status=2 AND t.object_type IN (3,4)
                      AND (t.expires_at IS NULL OR t.expires_at>statement_timestamp())
                      AND g.status=1 AND g.downstream_disclosure_allowed AND g.valid_from<=statement_timestamp()
                      AND (g.valid_to IS NULL OR g.valid_to>statement_timestamp())
                      AND 'harvest-lots'=ANY(g.entity_categories) AND 'traceability'=ANY(g.entity_categories) AND s.farm_id=ANY(g.farm_ids)
                      AND (cardinality(g.season_ids)=0 OR s.id=ANY(g.season_ids))
                      AND (cardinality(g.commodities)=0 OR z.crop=ANY(g.commodities))
                      AND EXISTS (SELECT 1 FROM retail.read_granted_product_lineage(g.id,t.object_type,t.object_id) l WHERE l.from_type=2 AND l.from_id=h.id)
                )
                SELECT jsonb_strip_nulls(jsonb_build_object(
                    'origin',CASE WHEN 'origin'=ANY(a.policy_attributes) AND ('*'=ANY(a.grant_attributes) OR 'origin'=ANY(a.grant_attributes)) THEN jsonb_build_object('farm',a.farm_name,'countryCode',a.country_code,'farmId',a.farm_id) END,
                    'crop',CASE WHEN 'crop'=ANY(a.policy_attributes) AND ('*'=ANY(a.grant_attributes) OR 'crop'=ANY(a.grant_attributes)) THEN to_jsonb(a.crop) END,
                    'variety',CASE WHEN 'variety'=ANY(a.policy_attributes) AND ('*'=ANY(a.grant_attributes) OR 'variety'=ANY(a.grant_attributes)) THEN to_jsonb(a.variety) END,
                    'lotCode',CASE WHEN 'lotCode'=ANY(a.policy_attributes) AND ('*'=ANY(a.grant_attributes) OR 'lotCode'=ANY(a.grant_attributes)) THEN to_jsonb(a.lot_code) END,
                    'harvestedAt',CASE WHEN 'harvestedAt'=ANY(a.policy_attributes) AND ('*'=ANY(a.grant_attributes) OR 'harvestedAt'=ANY(a.grant_attributes)) THEN to_jsonb(a.harvested_at) END,
                    'quantity',CASE WHEN 'quantity'=ANY(a.policy_attributes) AND ('*'=ANY(a.grant_attributes) OR 'quantity'=ANY(a.grant_attributes)) THEN jsonb_build_object('quantity',a.quantity,'unit',a.unit) END,
                    'quality',CASE WHEN 'quality'=ANY(a.policy_attributes) AND 'quality-assessments'=ANY(a.entity_categories) THEN COALESCE((SELECT jsonb_agg(jsonb_build_object('metric',q.metric,'numericResult',q.numeric_result,'textResult',q.text_result,'unit',q.unit,'passed',q.passed,'assessedAt',q.assessed_at) ORDER BY q.assessed_at DESC) FROM traceability.quality_assessments q WHERE q.tenant_id=a.producer_tenant_id AND q.object_type=2 AND q.object_id=a.harvest_id),'[]'::jsonb) END,
                    'compliance',CASE WHEN 'compliance'=ANY(a.policy_attributes) AND 'evidence'=ANY(a.entity_categories) THEN (SELECT jsonb_build_object('scorePercent',c.score_percent,'conforms',c.conforms,'completedAt',c.completed_at) FROM compliance.assessments c WHERE c.tenant_id=a.producer_tenant_id AND c.farm_id=a.farm_id AND c.status=4 ORDER BY c.completed_at DESC LIMIT 1) END
                )) FROM authorized a
            $fn$;

            REVOKE ALL ON FUNCTION retail.granted_product_producer(uuid,integer,uuid) FROM PUBLIC;
            REVOKE ALL ON FUNCTION retail.read_granted_product_lineage(uuid,integer,uuid) FROM PUBLIC;
            REVOKE ALL ON FUNCTION retail.resolve_granted_origin_presentation(text,uuid) FROM PUBLIC;
            DO $grant$ BEGIN IF EXISTS(SELECT 1 FROM pg_roles WHERE rolname='murimios_app') THEN
                GRANT EXECUTE ON FUNCTION retail.granted_product_producer(uuid,integer,uuid),retail.read_granted_product_lineage(uuid,integer,uuid),retail.resolve_granted_origin_presentation(text,uuid) TO murimios_app;
            END IF; END $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION IF EXISTS retail.resolve_granted_origin_presentation(text,uuid);
            DROP FUNCTION IF EXISTS retail.read_granted_product_lineage(uuid,integer,uuid);
            DROP FUNCTION IF EXISTS retail.granted_product_producer(uuid,integer,uuid);
            ALTER TABLE retail.transparency_tokens DROP CONSTRAINT ck_transparency_token;
            ALTER TABLE retail.transparency_tokens ADD CONSTRAINT ck_transparency_token CHECK (status BETWEEN 1 AND 2 AND object_type = 2 AND token_hash ~ '^[0-9a-f]{64}$' AND (expires_at IS NULL OR expires_at > issued_at));
            ALTER TABLE retail.disclosure_policies DROP CONSTRAINT ck_disclosure_policy;
            ALTER TABLE retail.disclosure_policies ADD CONSTRAINT ck_disclosure_policy CHECK (status BETWEEN 1 AND 3 AND policy_version > 0 AND cardinality(attributes) > 0 AND attributes <@ ARRAY['origin','crop','variety','lotCode','harvestedAt','quantity','quality','compliance','lineage']::text[]);
            """);
    }
}
