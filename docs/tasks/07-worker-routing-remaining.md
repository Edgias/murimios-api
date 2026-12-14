# 07. Per-database worker stores: ingestion, MQTT, analytics, lifecycle

Size: L. Migration: maybe. Depends on: 06 (reuse its per-database mechanism).

## Goal

Finish dedicated-database background coverage so that every worker processes
tenants wherever their data lives. After this task the "enterprise placement"
claim is true for background work, not only for API requests.

## Context

Still built from the single `workerConnection` in `src/Worker/Program.cs`:

| Store | File | Worker |
| --- | --- | --- |
| `PostgresScheduledIngestionStore` | `src/Infrastructure/Integrations/ScheduledIngestionStore.cs` | `ProviderIngestionWorker` |
| `PostgresMqttSubscriptionStore` | `src/Infrastructure/Integrations/MqttSubscriptionStore.cs` | `MqttSubscriptionWorker`, `MqttSubscriptionLoader`, `MqttMessageProcessor` |
| `PostgresAnalyticsMaintenanceStore` | `src/Infrastructure/BackgroundJobs/Analytics/AnalyticsMaintenanceStore.cs` | `AnalyticsMaintenanceWorker` |
| `PostgresConnectedDataLifecycleStore` | `src/Infrastructure/Integrations/ConnectedDataLifecycleStore.cs` | `ConnectedDataLifecycleWorker` |

These workers already call `WorkerTenantContext.Resolve(tenantId)` after claiming
a job, so the per-job `PlatformDbContext` work is routed correctly. The gap is
the claim itself: it only looks in the control database.

## Design constraints

1. Use the mechanism from task 06. Do not build a second one.
2. Partition maintenance in `ConnectedDataLifecycleWorker` must run in every
   database, because each has its own sensor and telemetry partitions.
3. MQTT: subscriptions are loaded from every database. Two databases must never
   cause the same broker subscription to be opened twice for one tenant; a
   tenant has exactly one primary placement, so key subscriptions by tenant and
   skip rows found in a database that is not that tenant's current placement.
4. Guard against double processing during a migration cutover: only process a
   tenant's rows from the database its active primary placement points at
   (`TenantDatabaseRouteResolver`). Rows left in the source database after
   cutover are retained for rollback and must not be processed.
5. One failing database does not block the others.

## Tests

- Extend the two-database opt-in test from task 06 with one case per worker:
  a scheduled ingestion job, an MQTT subscription load, an analytics maintenance
  job and a lifecycle partition check in the second database.
- A test for constraint 4: the same tenant has rows in both databases and only
  the placed one is processed.

## Scope limits

- No provisioning, replication or failover work.
- Do not change the tenant migration execution lifecycle.

## Acceptance criteria

- No store in `src/Worker/Program.cs` is constructed directly from
  `workerConnection` except where a comment explains why it must be
  control-database only.
- New tests pass; existing opt-in suite still passes.
- Routing document, handoff "Known failures" bullet, gap audit "Enterprise" row
  and `status.json` D022 updated.
