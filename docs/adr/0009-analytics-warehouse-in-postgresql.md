# 0009. Analytics warehouse in PostgreSQL and the thresholds for moving it

- Status: Proposed (as built). The thresholds below are proposals for the owner
  to confirm.
- Date: 2026-12-14
- Related tasks: [04](../tasks/04-analytics-maintenance-isolation.md),
  [09](../tasks/09-currency-translation.md), [10](../tasks/10-practice-analytics.md).

## Context

The engineering plan's ninth ADR asked for a growth path "materialised views,
then star schema, then columnar", with measured thresholds for each step, and
set two rules: season analytics under 2 s, and no analytics query reading the
operational tables synchronously. The PostgreSQL-only decisions
([0005](0005-time-series-postgresql-partitions.md),
[0006](0006-coordination-and-quotas-in-postgresql.md)) apply here too.

## Decision

As built, the warehouse is a set of tables in the `analytics` schema of the
main database, filled by background projection, not materialised views.

- **Projections.** A projection run (`analytics.projection_runs`) is scheduled
  by `analytics.projection_schedules` or by outbox-driven refresh requests,
  claimed by the worker with a lease ([0006](0006-coordination-and-quotas-in-postgresql.md)),
  and executed by `AnalyticsProjectionEngine`, which reads operational data
  once and writes typed `AnalyticsFact` rows (crop, operations, livestock and
  finance metrics, actual or plan) to `analytics.facts`.
- **Dimensions and rollups.** `analytics.dimension_snapshots` keeps versioned
  dimension values; `analytics.refresh_warehouse` builds
  `analytics.farm_metric_rollups` from facts. Sensor and telemetry daily
  rollups come from retention ([0005](0005-time-series-postgresql-partitions.md)).
- **Read path.** Dashboards, crop comparison, KPI queries and benchmarks read
  facts and rollups only. Every analytics table has forced row-level security.
- **Benchmarks across tenants** run through `analytics.benchmark_metric`, which
  returns percentiles only when the cohort reaches the cohort definition's
  `MinimumCohortSize`, so no single farm's value is exposed.
- **Governance.** KPI definitions, cohort definitions and predictive-model
  definitions are versioned with lifecycle guards; retention policies cover
  failed projections.

**Growth path and proposed thresholds.** Move to the next step only when a
threshold is measured in production for at least a week:

| Step | Move when |
| --- | --- |
| 1. Now: fact and rollup tables in the main database | (current) |
| 2. Monthly-partitioned `analytics.facts`, and analytics reads moved to a PostgreSQL read replica | `analytics.facts` above about 100 million rows; or season dashboard above 2 s p95; or `refresh_warehouse` not finishing inside its schedule; or analytics using more than about 25 % of database CPU |
| 3. Dedicated star schema in a separate PostgreSQL database, loaded by an ETL job | `analytics.facts` above about 500 million rows; or cross-farm and benchmark queries above 5 s p95 on the replica |
| 4. Columnar store (for example ClickHouse) fed from the outbox | Above about 2 billion fact rows, or interactive cross-tenant analytics the star schema cannot serve under 5 s p95 |

Steps 2 to 4 each need their own ADR and a hosting change
([0015](0015-hosting-single-digitalocean-droplet.md)).

## Consequences

- Everything stays in one transactional database: no second store, no ETL to
  keep running, and RLS protects analytics exactly as it protects operational
  data.
- Projections are eventually consistent: dashboards lag operational changes
  until the next run.
- Analytics competes for CPU and I/O with operational traffic on one droplet.
  That is the main reason step 2 exists.
- Facts compare currencies only like-for-like until task 09 adds translation,
  and management-practice comparison needs task 10.

## Evidence in code

- `src/Domain/AnalyticsProjectionRun/AnalyticsProjectionRun.cs`, `src/Domain/AnalyticsProjectionRun/AnalyticsFact.cs`, `src/Domain/AnalyticsProjectionRun/AnalyticsFactKind.cs`
- `src/Infrastructure/BackgroundJobs/Analytics/AnalyticsProjectionEngine.cs` - builds facts.
- `src/Infrastructure/BackgroundJobs/Analytics/AnalyticsMaintenanceStore.cs` - schedule, claim, complete, refresh and retention calls.
- `src/Worker/AnalyticsMaintenanceWorker.cs`
- `src/Infrastructure/Data/Config/AnalyticsProjectionRun/AnalyticsFactConfiguration.cs` - `analytics.facts`.
- `Infrastructure/Platform/Migrations/20260831234740_AddScheduledAnalyticsMaintenance.cs` - `claim_projection`, `refresh_warehouse`, rollup tables.
- `Infrastructure/Platform/Migrations/20260902154837_MatureAnalyticsWarehouse.cs` - `benchmark_metric` with the minimum cohort size.
- `src/Domain/BenchmarkCohortDefinition/BenchmarkCohortDefinition.cs`, `src/Domain/KpiDefinition/KpiDefinition.cs`, `src/Domain/AnalyticsDimensionSnapshot/AnalyticsDimensionSnapshot.cs`
- `src/Application/Analytics/FarmDashboard/FarmDashboardHandler.cs`, `src/Application/Analytics/CropComparison/CropComparisonHandler.cs`
- `tests/API.FunctionalTests/AnalyticsEndToEndTests.cs`, `tests/Infrastructure.IntegrationTests/AnalyticsTests.cs`
