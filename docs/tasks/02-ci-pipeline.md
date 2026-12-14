# 02. Continuous integration pipeline

Size: S. Migration: no. Depends on: 01.

## Goal

Every push and pull request to `Edgias/murimios-api` is built and tested
automatically, including the database-backed tests that nobody runs by hand.

## Context

There is no `.github/` folder. Task 01 leaves a written, working recipe for the
database tests; turn that recipe into a workflow.

## Deliverable

`.github/workflows/ci.yml` with:

1. A `build-test` job on `ubuntu-latest`: `actions/setup-dotnet` reading
   `global.json`, `dotnet restore`, `dotnet build MurimiOS.sln --no-restore
   -warnaserror:NU1903,NU1902`, `dotnet test MurimiOS.sln --no-build`.
2. A `database` job using a `postgis/postgis:17-3.5` service container: apply the
   role bootstrap script, run `dotnet ef database update`, run
   `dotnet ef migrations has-pending-model-changes`, then the functional tests
   with `MURIMIOS_RUN_INTEGRATION_TESTS=1`, excluding `ApiLoadTests`.
3. NuGet package caching keyed on the project files.
4. Test results uploaded as an artifact on failure.

## Scope limits

- CI only. No deployment, container publishing, infrastructure code or secrets.
- Do not weaken or skip a failing test to get a green run. If a database test
  fails in CI but passed in task 01, report it.
- Pin third-party actions to a major version tag at minimum.

## Acceptance criteria

- The workflow runs green on the pull request that adds it.
- A deliberately broken contract baseline or an un-migrated model change would
  fail the pipeline (explain in the PR how you checked this, without committing
  the breakage).
- `README.md` gains a short "Continuous integration" section.
- Gap audit "Operations" row and `status.json` D026 mention that CI exists and
  that CD, IaC and release security remain open.
