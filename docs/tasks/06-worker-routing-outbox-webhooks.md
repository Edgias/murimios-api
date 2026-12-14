# 06. Per-database worker stores: outbox and webhooks

Size: L. Migration: maybe (only if a database needs a function it lacks).
Depends on: 01.

## Goal

A tenant whose primary placement is a dedicated database gets its outbox
messages published and its webhooks delivered. Today that tenant's rows are
never claimed.

## Context

- `src/Worker/Program.cs` builds `PostgresOutboxStore` and `PostgresWebhookStore`
  from the single `workerConnection`. Their claim queries
  (`messaging.claim_outbox(...)` and the webhook equivalent) therefore only ever
  see the control database.
- After a tenant migration, that tenant's outbox and webhook rows are written in
  its dedicated database (the API routes there through
  `TenantConnectionInterceptor`), where no worker looks.
- `TenantDatabaseRegistry` (`src/Infrastructure/Data/Enterprise/
  TenantDatabaseRouting.cs`) already exposes `DatabaseKeys` and
  `GetConnectionString(key)`. `TenantMigrationWorker` is the only worker that
  uses it.
- Read `docs/tenant-database-routing-and-migration.md` first.

## Design constraints

1. Introduce one shared mechanism that task 07 will reuse: a small factory or
   enumerator that yields a store instance per configured database key, created
   lazily and cached. Put it beside the registry in Infrastructure.
2. `OutboxWorker` and `WebhookWorker` iterate every configured database each
   polling cycle. A failure or outage in one database must be logged and must
   not stop the others from being processed in that cycle.
3. Leases, lock tokens, retry backoff and dead-lettering keep their current
   semantics within each database. Do not add cross-database transactions.
4. Unknown or unreachable database keys fail closed for that key only.
5. With one configured database the behaviour, queries and timing must be the
   same as today.
6. Telemetry (`src/Infrastructure/Observability`) tags each cycle with the
   database key, never the connection string.

## Tests

- Unit tests for the enumerator: one key, several keys, one failing key.
- An opt-in database test using two databases on the same PostgreSQL server,
  both migrated: write an outbox row and a webhook delivery in the second
  database and assert the worker components claim and complete both. Follow the
  style of `ConnectedDataLifecycleIntegrationTests.cs` and add the second
  connection through a new environment variable documented in the handoff.

## Scope limits

- Outbox and webhook paths only. Ingestion, MQTT, analytics and lifecycle are
  task 07.
- No changes to the migration worker or the placement API.
- No automatic database provisioning.

## Acceptance criteria

- Both workers process rows in every configured database, proved by the new
  database test.
- Existing outbox and webhook tests pass unchanged.
- `docs/tenant-database-routing-and-migration.md` gains a "Background workers"
  section describing which workers are routed after this task and which are not.
- `status.json` D022 updated to reflect partial completion.
