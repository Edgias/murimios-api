# 01. Database-backed verification on .NET 11

Size: S. Migration: no. Depends on: the .NET 11 upgrade being merged.

## Goal

Prove that the upgrade to EF Core 11 and Npgsql 11 behaves correctly against real
PostgreSQL/PostGIS, and record a trustworthy test baseline. The default test run
skips every database test, so this has never been checked on .NET 11.

## Context

- 27 `IntegrationFact` tests and 1 `LoadFact` test in `tests/API.FunctionalTests`
  are skipped unless `MURIMIOS_RUN_INTEGRATION_TESTS=1` (and
  `MURIMIOS_RUN_LOAD_TESTS=1`) are set. See `IntegrationFactAttribute.cs`.
- The recipe for a disposable migrated database is in `NEW_MACHINE_HANDOFF.md`
  under "Dependencies and fresh verification".
- `compose.dev.yaml` maps PostgreSQL to host port 55432. On the owner's machine
  that port is already used by an unrelated container. Do not stop other
  containers; run the MurimiOS database on a different host port and set the
  connection strings accordingly.

## Steps

1. Start `postgis/postgis:17-3.5` with `docker/postgres/init/10-app-role.sql`
   applied, on a free port.
2. `dotnet tool restore`, then run
   `dotnet ef migrations has-pending-model-changes` for `PlatformDbContext`.
3. Apply all migrations to an empty database with `dotnet ef database update`.
4. Run the opt-in integration tests, then the load test, as the restricted
   `murimios_app` role.
5. Run `dotnet run --project tools/SeedData` against the same database.
6. Start the API and the Worker once in Development and confirm both reach a
   healthy state (`/health/ready`), then stop them.

## Scope limits

- Fix only failures caused by the framework upgrade (provider behaviour, SQL
  translation, type mapping). Record every other failure as a finding with the
  test name and error; do not fix it here. The known analytics isolation failure
  belongs to task 04.
- If `has-pending-model-changes` reports drift caused purely by EF Core 11
  conventions, do not edit old migrations. Report the drift and propose either a
  model configuration that restores the old shape or one new no-op-in-database
  migration, and stop for review.

## Acceptance criteria

- A new file `docs/verification/2026-12-dotnet11.md` lists the exact commands,
  the pass, fail and skip counts for each test project, the result of the model
  check, and every finding.
- `docs/deliverables/status.json` D001 is updated: `fresh_verification` reflects
  the real outcome and the date.
- No migration file under `Infrastructure/Platform/Migrations/` is modified.
