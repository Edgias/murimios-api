# 04. Analytics maintenance test isolation

Size: S. Migration: no. Depends on: 01.

## Goal

Settle the historical failure where an analytics maintenance assertion expected
one processed job and saw three (status D031), so the database suite is
deterministic when all tests share one database.

## Context

- Tests: `tests/API.FunctionalTests/AnalyticsEndToEndTests.cs`.
- Worker and store: `src/Worker/AnalyticsMaintenanceWorker.cs`,
  `src/Infrastructure/BackgroundJobs/Analytics/AnalyticsMaintenanceStore.cs`.
- The maintenance store claims due jobs globally across tenants. Other tests in
  the same run leave due jobs behind, so a global "processed count" assertion
  depends on what ran before it. This is the working theory, not a confirmed
  diagnosis.

## Steps

1. Reproduce: run the full opt-in suite against one fresh database and note
   whether the assertion fails; then run the analytics tests alone.
2. Decide which is wrong: the test (asserting on global state) or the store
   (claiming jobs it should not, for example already-retained ones).
3. Fix the real cause. If it is the test, assert on the jobs belonging to the
   tenant the test created. If it is the store, fix the claim query and add a
   regression test.

## Scope limits

- Do not make the test pass by loosening it to "at least one".
- Do not add per-test database creation to the whole suite; keep the fix local.

## Acceptance criteria

- The full opt-in suite passes three consecutive times against the same database
  without cleanup in between.
- The PR states the confirmed root cause.
- Gap audit "Known unchanged backend issues" and `status.json` D031 updated.
