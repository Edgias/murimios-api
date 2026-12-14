# 0002. Tenant isolation: shared schema with forced row-level security, plus dedicated-database placement

- Status: Proposed (as built)
- Date: 2026-12-14
- Related tasks: [06](../tasks/06-worker-routing-outbox-webhooks.md) and
  [07](../tasks/07-worker-routing-remaining.md) close the worker gap described below.

## Context

The engineering plan asked for EF Core query filters plus PostgreSQL row-level
security (RLS) as a backstop, and an ADR stating when a tenant moves to a
dedicated database. A leak of one tenant's farm, livestock or financial data to
another is the most serious failure the platform can have.

## Decision

- **Shared database, shared schema.** Every tenant-owned row carries
  `tenant_id`. Entities derive from `TenantEntity`.
- **Two layers of filtering.** `PlatformDbContext` applies a global query filter
  `TenantId == tenantContext.TenantId` to tenant entities and stamps every new
  row with the current tenant when it is saved. Underneath, every tenant-owned table has `ENABLE` and
  `FORCE ROW LEVEL SECURITY` and a `tenant_isolation` policy comparing
  `tenant_id` to the `app.tenant_id` session setting. Grants go to the
  `murimios_app` role, which the application connects as.
- **Session tenant.** `TenantConnectionInterceptor` runs
  `set_config('app.tenant_id', …)` whenever a connection opens, from the tenant
  resolved for the request (`TenantResolutionMiddleware`, `HttpTenantContext`)
  or for the worker job (`WorkerTenantContext`).
- **Inside a tenant**, organisation scope (an `ltree` path on
  `platform.org_nodes`) narrows access to farms, and explicit data grants
  (`DataGrant`) are the only route for cross-tenant sharing, with an audit row.
- **Dedicated databases.** A `TenantPlacement` records a tenant's `Mode`
  (`Shared` or `Dedicated`), `DatabaseKey`, region and residency country.
  `TenantDatabaseRegistry` maps database keys to connection strings from
  configuration; `TenantDatabaseRouteResolver` resolves a tenant to its database
  with a short cache. A `TenantMigrationJob`, run by `TenantMigrationWorker`, exports a
  tenant's rows to a checksummed artifact, validates and imports it into the
  target database and cuts over; `TenantMigrationWriteGuardMiddleware` answers
  writes with `423 Locked` while that runs.
- **When to use a dedicated database.** Not codified. Proposed triggers: a
  contractual or legal residency requirement the shared database's region
  cannot meet, a customer that requires physical separation, or one tenant's
  load measurably degrading others.

## Consequences

- A missing `WHERE` in hand-written SQL is still caught by RLS, because RLS is
  forced even for the table owner.
- Every new tenant-owned table must add RLS, the policy and grants in its
  migration (rule 4 in `docs/tasks/README.md`). Forgetting it is the main risk.
- Partitions created at run time (see [0005](0005-time-series-postgresql-partitions.md))
  must enable RLS on each partition; the partition function does.
- **Known gap.** The API routes to dedicated databases, but six of the seven
  worker stores use one `workerConnection`. Tenants on a dedicated database get
  no outbox, webhook, ingestion, MQTT, analytics or lifecycle processing until
  tasks 06 and 07 land. Only `TenantMigrationWorker` uses the registry.
- Real RLS behaviour is covered only by opt-in database tests
  (`IntegrationFact`), not by the default test run.

## Evidence in code

- `src/Domain/Common/TenantEntity.cs`
- `src/Infrastructure/Data/PlatformDbContext.cs` - `HasQueryFilter(x => x.TenantId == tenantContext.TenantId)` and tenant stamping in `SaveChanges`.
- `src/Infrastructure/Data/Interceptors/TenantConnectionInterceptor.cs` - sets `app.tenant_id`.
- `src/API/Infrastructure/Tenancy/TenantResolutionMiddleware.cs`, `src/API/Infrastructure/Tenancy/HttpTenantContext.cs`, `src/Worker/WorkerTenantContext.cs`
- `Infrastructure/Platform/Migrations/20260828091902_InitialPlatform.cs` - first RLS policies and the `org_nodes` path index.
- `Infrastructure/Platform/Migrations/20260829220623_AddFinanceAndProfitability.cs` - the reference pattern for RLS, policy and grants.
- `src/Infrastructure/Identity/OrganisationScopeAccess.cs`, `src/Domain/DataGrant/DataGrant.cs`, `src/Domain/DataGrant/CrossTenantAccessAudit.cs`
- `src/Domain/TenantPlacement/TenantPlacement.cs`, `src/Domain/TenantPlacement/TenantDatabaseMode.cs`
- `src/Infrastructure/Data/Enterprise/TenantDatabaseRouting.cs`, `src/Infrastructure/Data/Enterprise/TenantMigrationExecution.cs`
- `src/Infrastructure/DependencyInjection/TenantRoutingServiceCollectionExtensions.cs`
- `src/API/Infrastructure/Tenancy/TenantMigrationWriteGuardMiddleware.cs`, `src/Worker/TenantMigrationWorker.cs`
- `src/Worker/Program.cs` - the single `workerConnection` behind the known gap.
- `tests/API.FunctionalTests/PostgresRlsTests.cs`, `tests/Infrastructure.IntegrationTests/TenantDatabaseRoutingTests.cs`
