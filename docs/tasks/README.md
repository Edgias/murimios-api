# Backend implementation tasks

Written 14 December 2026 after upgrading the backend to .NET 11 and checking the
documentation against the code. Each task file in this folder is a self-contained
brief for one implementation agent. Nothing here has been implemented yet.

This folder supersedes the "recommended resume order" in
[`../deliverables/status.json`](../deliverables/status.json) for choosing the next
piece of work. The original requirements in [`../requirements/`](../requirements/)
are unchanged and still authoritative for scope.

## What was verified on 14 December 2026

Verified by building, running tests and reading code, not by trusting the older
documents.

| Check | Result |
| --- | --- |
| `dotnet build MurimiOS.sln` on SDK 11.0.100 | 0 errors. 18 warnings, all `CS0618` obsolete EF raw-SQL calls (task 03). |
| `dotnet test MurimiOS.sln` (default run) | 254 tests: 226 passed, 28 skipped, 0 failed. |
| The 28 skipped tests | 27 `IntegrationFact` and 1 `LoadFact` in `tests/API.FunctionalTests`. They need a migrated PostgreSQL database and were **not run** (task 01). |
| OpenAPI contract baseline | Unchanged and passing. |
| `dotnet ef migrations has-pending-model-changes` under EF Core 11 | **Not run** (needs the design-time database; task 01). |
| CI pipeline, IaC, ADR folder | None exist in the repository. |

Test-count caveat: `tests/Infrastructure.IntegrationTests` (129 tests) runs on the EF
in-memory provider and adapter fakes without a database server. Its name does not mean PostgreSQL coverage.
Real database, row-level-security and worker behaviour is covered only by the 27
opt-in tests.

### Documentation accuracy

`docs/backend-gap-audit.md` and `docs/deliverables/status.json` were spot-checked
claim by claim against the source and held up. Treat them as accurate descriptions
of what exists. The older "complete" annotations in
`docs/agri-platform-development-plan.md` overstate things and should be ignored in
favour of the gap audit.

Claims confirmed in code:

- All seven worker stores are constructed with the single `workerConnection` in
  `src/Worker/Program.cs`. Only `TenantMigrationWorker` uses the tenant database
  registry. Tenants moved to a dedicated database get no outbox, webhook,
  ingestion, MQTT, analytics or lifecycle processing (tasks 06 and 07).
- `EnterpriseConsolidationEngine` filters transactions by `x.Currency == currency`.
  Other currencies are silently left out; there is no exchange-rate concept
  anywhere in `src/` (task 09).
- `GetRotationHandler` is a 37-line read of approved and superseded plan
  allocations per field. There is no planner and no sequence rule (task 11).
- `CropComparisonHandler` groups analytics facts by crop and variety only. Nothing
  in Analytics refers to management practices (task 10).
- `GeospatialImportParser` hard-codes SRID 4326 and rejects out-of-range
  coordinates. A `.prj` file is never read (task 12).
- `MachineryTaskFile` is a status record (received, validated, applied, delivered,
  rejected) with an object key and checksum. No code parses or produces ISOXML
  task data. The three `Canonical*RestAdapter` classes only pull data in (task 13).
- Notifications are in-app records only. There is no email, SMS or other delivery
  adapter, so supplier action links cannot leave the system (task 14).
- `ResolveTransparencyHandler` resolves harvest lots only (task 15).
- Legacy endpoints: `EquipmentEndpoints` and `EquipmentCategoryEndpoints` both
  declare `MapMachineryCategories`, and the production host never registers
  MediatR for `MurimiOSDbContext` (task 05).
- No source file references TimescaleDB or Redis.

Found during the upgrade and not in the older documents:

- With legacy endpoints enabled, Swagger generation failed on .NET 11 because
  group validation metadata and an explicit `.Produces(400)` both describe status
  400. `SingleResponsePerStatusCodeProvider` now keeps one response per status
  code. Task 16 removes the need for it.
- Many handlers and domain classes carry whole methods on single lines of 400 to
  900 characters. This is a readability cost for every task below. Do not reformat
  files you are not otherwise changing.

## Rules for every task

1. Read [`../../AGENTS.md`](../../AGENTS.md) first. Its preservation rules apply:
   tenant filters, forced row-level security, organisation scope, append-only
   audit, outbox records and idempotent offline commands must keep working.
2. One task, one branch, one pull request. Branch from current `master`.
3. Layering: Domain has no dependencies on other projects; Application references
   Domain only and has no ASP.NET types; Infrastructure implements Application
   ports; API and Worker are composition roots. New use cases go in
   `src/Application/{Feature}/{UseCase}/` as Dispatcher command or query plus
   handler, with a thin endpoint in `src/API/Endpoints/{Feature}/{UseCase}/`.
   `tests/ArchitectureTests` enforces this, including no cross-slice dependencies.
4. Migrations: never edit, rename or regenerate an existing file in
   `Infrastructure/Platform/Migrations/`. Add a new one with
   `dotnet ef migrations add <Name> --project src/Infrastructure --startup-project src/API --context PlatformDbContext --output-dir ../../Infrastructure/Platform/Migrations`
   and confirm the files land in that folder with the same namespace as the
   existing migrations. Every new tenant-owned table needs `ENABLE` and `FORCE ROW
   LEVEL SECURITY`, a tenant policy and grants to `murimios_app`, following the
   pattern in `20260829220623_AddFinanceAndProfitability.cs`.
5. Migration tasks cannot merge in parallel because they share one model
   snapshot. Tasks marked "Migration: yes" merge one at a time. If another
   migration lands first, delete only your own new migration files, rebase, and
   generate yours again.
6. API contract: a task that adds or changes routes must update
   `tests/API.FunctionalTests/Contracts/platform-openapi.json` by running the
   contract test with `MURIMIOS_CAPTURE_API_CONTRACT=1`, then review the diff and
   confirm it contains only the intended routes. A task that is not meant to
   change routes must leave the baseline untouched.
7. Definition of done for every task: `dotnet build MurimiOS.sln` adds no new
   warnings; `dotnet test MurimiOS.sln` passes; database-backed tests you add or
   touch pass against a fresh disposable database using the recipe in
   [`../../NEW_MACHINE_HANDOFF.md`](../../NEW_MACHINE_HANDOFF.md); the gap audit
   row and `status.json` entry for the area are updated to say what now exists.
8. Do not call live providers, send real messages, deploy or touch production
   data. Use fakes and recorded fixtures.
9. If a task turns out to need a product decision that is not written down, stop
   and report it in the pull request instead of guessing.

## Tasks and order

| # | Task | Size | Migration | Depends on |
| --- | --- | --- | --- | --- |
| 01 | [Database-backed verification on .NET 11](01-database-verification.md) | S | no | upgrade merged |
| 02 | [Continuous integration pipeline](02-ci-pipeline.md) | S | no | 01 |
| 03 | [Replace obsolete EF raw-SQL calls](03-ef-obsolete-raw-sql.md) | S | no | 01 |
| 04 | [Analytics maintenance test isolation](04-analytics-maintenance-isolation.md) | S | no | 01 |
| 05 | [Legacy endpoint composition](05-legacy-endpoint-composition.md) | S | no | none |
| 06 | [Per-database worker stores: outbox and webhooks](06-worker-routing-outbox-webhooks.md) | L | maybe | 01 |
| 07 | [Per-database worker stores: ingestion, MQTT, analytics, lifecycle](07-worker-routing-remaining.md) | L | maybe | 06 |
| 08 | [Architecture decision records](08-architecture-decision-records.md) | M | no | none |
| 09 | [Currency translation in consolidation](09-currency-translation.md) | M | yes | 01 |
| 10 | [Practice-based analytics comparison](10-practice-analytics.md) | M | yes | 01 |
| 11 | [Multi-season rotation planner](11-rotation-planner.md) | L | yes | 01 |
| 12 | [Shapefile reprojection and attribute mapping](12-shapefile-crs-attributes.md) | M | no | none |
| 13 | [ISOXML task data import and export](13-isoxml-task-data.md) | L | yes | 12 |
| 14 | [Notification delivery channel](14-notification-delivery.md) | M | yes | 01 |
| 15 | [Retail disclosure for products](15-retail-product-disclosure.md) | M | yes | 01 |
| 16 | [Swashbuckle upgrade](16-swashbuckle-upgrade.md) | S | no | 02 |

Suggested waves. Tasks inside a wave can run at the same time, except that
migration tasks merge one after another.

1. 01, 05, 08, 12
2. 02, 03, 04, 06
3. 07, 09, 10, 14
4. 11, 13, 15, 16

## Not tasks yet: decisions the owner must make

These gaps are real but an agent cannot close them without a choice that is not
recorded anywhere. Each becomes a task once decided.

| Gap | Decision needed |
| --- | --- |
| Production identity (status D025) | Which OIDC provider, and how recovery and credential delivery reach users. |
| Billing (D024) | Which payment processor; renewal and dunning rules. |
| Accounting and ERP connectors (D014) | Which named products to integrate first, and whether sync is two-way. |
| Machinery vendor integrations (D014) | Which vendor APIs matter. Task 13 covers the vendor-neutral ISOXML part only. |
| Time-series and cache (D013) | Accept native PostgreSQL partitions and database leases, or require TimescaleDB and Redis. Task 08 drafts the ADR recommending acceptance; the owner approves or rejects it. |
| Deployment, residency and disaster recovery (D023, D026) | Cloud target, regions, RPO and RTO. Task 02 covers CI only. |
| Compliance, EUDR, GS1 and livestock certification (D015, D016, D018) | Launch markets and schemes. The remaining work is external review and conformance testing, not code an agent can finish alone. |
| Public API write coverage (D020) | Which modules need public write access, if any. |
| Legacy endpoints (D032) | Keep them or delete them. Task 05 makes them work behind the existing flag; deleting is the alternative. |
| AI-assisted features (D029), landing page (D028), PWA (D027) | Out of scope for the backend task list. |
