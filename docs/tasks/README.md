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
  MediatR for `MurimiOSDbContext`. The owner has since decided to delete the
  legacy endpoints (task 05).
- No source file references TimescaleDB or Redis.

Found during the upgrade and not in the older documents:

- With legacy endpoints enabled, Swagger generation failed on .NET 11 because
  group validation metadata and an explicit `.Produces(400)` both describe status
  400. `SingleResponsePerStatusCodeProvider` now keeps one response per status
  code. Tasks 05 and 16 remove the need for it.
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

## Owner decisions recorded 14 December 2026

| Topic | Decision | Tasks |
| --- | --- | --- |
| Identity | ASP.NET Core Identity, hosted by MurimiOS. | 17 |
| Payments | Stripe first, behind a port so the provider can be swapped. | 18 |
| Accounting | QuickBooks first. | 19 |
| Machinery vendors | The most used in the USA and the EU first. Planned order: John Deere, CNH, then agrirouter. | 20, 21 |
| TimescaleDB and Redis | Use them if they are free, otherwise PostgreSQL. Both are free to self-host (see below). | 24, 25 |
| Hosting | A DigitalOcean droplet. | 22 |
| Launch markets | The USA, the EU and Africa. In Africa, first Zimbabwe, South Africa, Botswana, Zambia, Tanzania, Uganda and Kenya. | 23, 26, 27, 28 |
| Legacy endpoints | Delete them. | 05 |

On TimescaleDB and Redis: both are free to run on the droplet. TimescaleDB
Community Edition is free under a licence that only forbids reselling it as a
database service. Redis 8 is AGPLv3 and its fork Valkey is BSD. By the owner's
rule that means the original requirement stands, so tasks 24 and 25 exist. They
are placed last and marked "confirm before starting", because on a single
droplet each adds a service to run, back up and keep in memory, and the current
PostgreSQL approach already works. The planner's recommendation is to run on
PostgreSQL until measurements show a need. The owner decides.

## Tasks and order

| # | Task | Size | Migration | Depends on |
| --- | --- | --- | --- | --- |
| 01 | [Database-backed verification on .NET 11](01-database-verification.md) | S | no | upgrade merged |
| 02 | [Continuous integration pipeline](02-ci-pipeline.md) | S | no | 01 |
| 03 | [Replace obsolete EF raw-SQL calls](03-ef-obsolete-raw-sql.md) | S | no | 01 |
| 04 | [Analytics maintenance test isolation](04-analytics-maintenance-isolation.md) | S | no | 01 |
| 05 | [Delete legacy endpoints](05-delete-legacy-endpoints.md) | M | no | none |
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
| 16 | [Swashbuckle upgrade](16-swashbuckle-upgrade.md) | S | no | 02, 05 |
| 17 | [ASP.NET Core Identity](17-aspnet-core-identity.md) | L | yes | 05, 14 |
| 18 | [Payment provider port and Stripe adapter](18-payments-stripe.md) | L | yes | 01, 14 |
| 19 | [QuickBooks Online accounting connector](19-quickbooks-connector.md) | L | maybe | 07, 09 |
| 20 | [John Deere Operations Center connector](20-john-deere-operations-center.md) | L | maybe | 07, 13 |
| 21 | [CNH FieldOps connector](21-cnh-fieldops.md) | M | no | 20 |
| 22 | [DigitalOcean droplet deployment](22-digitalocean-deployment.md) | L | no | 02, 05 |
| 23 | [United States traceability and compliance pack](23-us-fsma-204-pack.md) | M | no | 01 |
| 24 | [TimescaleDB for sensor and telemetry data](24-timescaledb.md) | L | yes | 01, 07, 22, owner confirmation |
| 25 | [Redis-compatible cache and rate limiting](25-redis-cache.md) | M | no | 01, 22, owner confirmation |
| 26 | [Africa launch markets: verified requirements](26-africa-market-requirements.md) | M | no | none |
| 27 | [Market profiles for the launch countries](27-africa-market-profiles.md) | M | maybe | 09 |
| 28 | [Second payment adapter for African markets](28-african-payments-adapter.md) | L | maybe | 18, owner choice of provider |

Suggested waves. Tasks inside a wave can run at the same time, except that
migration tasks merge one after another.

1. 01, 05, 08, 12, 26
2. 02, 03, 04, 06, 14, 23
3. 07, 09, 10, 13, 17, 22
4. 11, 15, 16, 18, 19, 20, 27
5. 21, then 28 once a provider is chosen, and 24 and 25 if confirmed

The shortest path to something a paying customer can sign in to and use on a
real server is 01, 05, 02, 14, 17, 22, 18.

## Still open

| Gap | What is needed |
| --- | --- |
| Payment entity and African provider | Which legal entity holds the merchant accounts, and in which country. Stripe does not appear to open accounts in any of the seven African launch countries, so the Stripe adapter needs a US or EU entity, and task 28 needs a chosen regional provider. |
| Africa country requirements | Task 26 researches them. Livestock, compliance and data-protection briefs for the seven countries follow from its findings. |
| Data residency | One droplet is one region. An EU region is recommended in task 22. Whether US or African customers need their data elsewhere is undecided. |
| US livestock and pesticide data | Animal disease traceability, veterinary inspection certificates and US pesticide label data have no brief yet. |
| agrirouter and other machinery vendors | Third connector after tasks 20 and 21; brief to be written once those have set the pattern. |
| Two-way ERP beyond QuickBooks | No ERP product chosen. |
| External certification (status D015, D016, D018) | GS1 EPCIS conformance, EUDR and scheme reviews, and livestock provider certification need outside parties. |
| Public API write coverage (D020) | Which modules need public write access, if any. |
| Disaster recovery beyond backups (D023) | A single droplet has no failover. Recovery time is restore time. |
| AI-assisted features (D029), landing page (D028), PWA (D027) | Outside the backend task list. The PWA needs its own task to adopt the sign-in flow from task 17. |
