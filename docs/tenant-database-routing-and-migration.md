# Tenant database routing and migration

MurimiOS keeps tenant placement and migration state in a control database. Before EF opens a tenant connection, the API and worker resolve the active primary placement through the control database and replace the unopened connection with the configured destination connection. Database credentials never appear in placement rows: `database_key` is only an opaque key into deployment configuration.

## Configuration

Every API and worker host must define the same database-key catalogue. A value may name an entry under `ConnectionStrings` or be a directly injected PostgreSQL connection string.

```json
{
  "ConnectionStrings": {
    "MurimiOS": "...",
    "TenantAcme": "..."
  },
  "TenantDatabases": {
    "ControlDatabaseKey": "primary",
    "RouteCacheSeconds": 15,
    "Connections": {
      "primary": "MurimiOS",
      "acme-dedicated": "TenantAcme"
    }
  }
}
```

Unknown database keys fail closed. The migration API rejects an unconfigured destination. A non-control primary placement cannot be activated directly; only a completed migration can perform that cutover.

Each destination must already have the complete MurimiOS schema, extensions, least-privilege application role, row-level-security policies, and the same EF migration version as the source. Provisioning credentials should remain outside the application process; infrastructure automation provisions the database and injects only its runtime connection string.

## Background workers

The worker host builds its database-key catalogue from the same `TenantDatabases` section. `ConnectionStrings:MurimiOSWorker` (or `MurimiOS`) is the control database.

Routed after task 06:

- **Outbox** (`OutboxWorker`) and **webhooks** (`WebhookWorker`) run one polling cycle across every configured database key, control database first and the others in ordinal order. `TenantDatabaseStores<T>` (`src/Infrastructure/Data/Enterprise/TenantDatabaseStores.cs`) creates one store per key on first use and caches it for the life of the host.
- Each database keeps its own claim functions (`messaging.claim_outbox`, `external_api.claim_webhook_deliveries`), so leases, lock tokens, retry backoff and dead-lettering behave exactly as before inside each database. There are no cross-database transactions.
- A failure in one database is logged, counted in `murimios.worker.database_cycle_failures` and skipped for one poll interval; the other databases are still processed in that cycle. A key that is not configured fails closed.
- Each cycle starts an `outbox.database_cycle` or `webhook.database_cycle` activity tagged with `murimios.database.key`. Connection strings never appear in telemetry or logs.
- With only the control database configured, the queries, batch sizes and poll timing are the same as before.

Routed after task 07, with the same per-key stores, failure isolation and telemetry (`provider_ingestion`, `mqtt_discovery`, `analytics_maintenance` and `connected_data_lifecycle` cycles):

- **Provider ingestion** (`ProviderIngestionWorker`) schedules due feeds and claims one job per database per cycle.
- **MQTT subscriptions** (`MqttSubscriptionWorker`) are discovered in every database. Sessions are keyed by tenant and feed and remember the database they came from, so a cutover restarts the session against the new placement. If a database cannot be read, its existing sessions are kept until it answers again.
- **Analytics maintenance** (`AnalyticsMaintenanceWorker`) schedules, claims, refreshes the warehouse (each database on its own timer) and runs retention per database.
- **Connected-data lifecycle** (`ConnectedDataLifecycleWorker`) runs partition maintenance in every database, because each has its own sensor and telemetry partitions, and claims derived-media deletions per database.

Placement guard for these four workers (constraint against double processing during a cutover):

- At the start of each cycle the worker reads the active primary placements outside the control database with `enterprise.list_dedicated_tenant_placements` (same choice as `enterprise.resolve_tenant_database_key`). The control database then processes every tenant except those placed elsewhere; any other database processes only the tenants placed in it. A placement that names an unconfigured key matches no database.
- That scope is passed to the claim and sweep functions as `p_only_tenants` / `p_except_tenants` (overloads added by migration `20261215203000_ScopeWorkerClaimsToTenantPlacement`; the unscoped originals are unchanged for older workers). Retention, which deletes raw readings, and the warehouse refresh are scoped too, so retained source rows are neither changed nor deleted.
- After a claim, `TenantDatabaseRouteResolver.IsPlacedInAsync` confirms that the tenant's route still points at the database the row came from (refreshing a stale cached route once). If not, the row is left alone for rollback and its lease simply expires.
- If the control database cannot be read, no tenant work runs in that cycle: the control database is the routing authority.

Not yet scoped by placement: outbox and webhook claims (task 06) still process every row in each database. Tenant migration (`TenantMigrationWorker`) deliberately coordinates through the control database and opens source and destination connections itself.

The opt-in tests in `WorkerDatabaseRoutingIntegrationTests` prove the routed paths: outbox and webhooks, one case each for ingestion, MQTT, analytics and lifecycle in the second database, and a tenant with rows in both databases whose source copy is not processed. It needs a second migrated database on the same server in `MURIMIOS_TEST_SECOND_CONNECTION`; see `NEW_MACHINE_HANDOFF.md`.

## Execution lifecycle

Creating `POST /api/v1/enterprise/migration-jobs` leaves a draft job for the worker. The worker then:

1. Atomically leases the job in the control database and moves it to `Exporting`.
2. Activates the API write guard and waits for the configured drain interval.
3. Enumerates top-level tenant tables in foreign-key order under the source tenant's RLS context.
4. Writes an authenticated encrypted record artifact using the shared ASP.NET Core Data Protection key ring.
5. Stores its SHA-256 digest, byte and row counts, table manifest, and source schema version.
6. Reopens and authenticates every record, verifies the tenant ID and digest, and requires the destination schema version to match.
7. Imports under the destination tenant's RLS context in a single transaction using conflict-safe inserts.
8. Verifies every destination table count against the export manifest.
9. Atomically closes the source primary placement, creates the destination placement, completes the job, and invalidates the route cache.

Migration management tables remain in the control database and are deliberately excluded from data-plane artifacts. Reads remain available during execution; non-control writes receive HTTP `423` with code `tenant_migration_write_locked`. Only cancellation and explicit failure remain manual transitions—operators cannot manually mark an unvalidated export or import complete.

## Artifact storage and key management

The worker stores artifacts below `TenantMigrationExecution:ArtifactRoot`. The directory must be durable, private to the migration worker, backed up appropriately, and shared by the worker instance that may resume a lease. Every record is independently authenticated and encrypted by the `MurimiOS.TenantMigrationArtifact.v1` Data Protector. API and worker instances must share the protected Data Protection key ring; loss of that ring makes existing artifacts intentionally unreadable.

For cross-region production deployments, mount the artifact root on an encrypted replicated object/filesystem gateway and apply retention deletion after the rollback window. The source data is retained after cutover for rollback and must be isolated from normal application traffic, then purged under an approved retention policy.

## Operational controls

- Migration claims use database leases, bounded retries, exponential backoff, and `SKIP LOCKED` coordination.
- Re-import is idempotent, but any pre-existing or extra destination tenant rows cause the table-count validation to fail.
- Route results are cached briefly and explicitly invalidated at placement changes and cutover.
- Placement and migration endpoints always use the control database even after the tenant has moved.
- Run a live migration and rollback drill for every database/region topology before production use.
