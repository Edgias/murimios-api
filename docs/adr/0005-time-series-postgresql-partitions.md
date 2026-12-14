# 0005. Time-series storage: native PostgreSQL range partitions instead of TimescaleDB

- Status: Accepted (owner decision, 14 December 2026)
- Date: 2026-12-14
- Supersedes: the TimescaleDB requirement in the engineering plan.

## Context

The engineering plan's baseline stack was PostgreSQL with PostGIS and
TimescaleDB, with sensor and telemetry data in hypertables, continuous
aggregates and retention "from day one", and a separate store such as
ClickHouse only on measured evidence. TimescaleDB was never added. The code uses
native PostgreSQL declarative partitioning instead.

On 14 December 2026 the owner confirmed both TimescaleDB and Redis are free to
self-host and chose to stay on plain PostgreSQL anyway. Task 24, which would
have adopted TimescaleDB, was withdrawn; its number is not reused.

## Decision

- Raw time-series tables `connected.sensor_readings` and
  `connected.machinery_telemetry` are `PARTITION BY RANGE (observed_at)` with one
  partition per calendar year (UTC) and a `DEFAULT` partition.
- `connected.ensure_future_partitions(now, years_ahead)` creates the coming
  years' partitions, each with forced row-level security and the tenant policy
  ([0002](0002-tenant-isolation.md)). It takes an advisory lock so concurrent
  runs are safe, catches per-partition failures and records every run in
  `connected.partition_maintenance_runs`. `ConnectedDataLifecycleWorker` calls it
  on a schedule, three years ahead by default.
- Retention is per tenant: `analytics.retention_policies` sets raw sensor and
  telemetry retention between 30 and 3,650 days. `analytics.run_due_retention`,
  called by the analytics maintenance worker, first summarises expired raw rows
  into daily rollups (`analytics.sensor_daily_rollups`,
  `analytics.machinery_daily_rollups`) and then deletes them. Rollups outlive
  raw data. There is no continuous-aggregate equivalent: queries over recent
  data read the raw partitions.
- No TimescaleDB extension, hypertable or continuous aggregate exists, and none
  should be added without a new ADR.

## Consequences

- One fewer extension to install, upgrade and back up. Any PostgreSQL 17 with
  PostGIS works, including the `postgis/postgis` image the dev compose uses and
  a plain droplet ([0015](0015-hosting-single-digitalocean-droplet.md)).
- We maintain partitions, rollups and retention ourselves. If the lifecycle
  worker stops, rows land in the `DEFAULT` partition rather than failing, which
  is safe but slow and makes later partition creation for that range fail until
  the rows are moved. Alert on `Failed` or `Partial` maintenance runs.
- Retention deletes rows rather than dropping whole partitions, because
  partitions are per year and shared by tenants with different policies. This
  causes table bloat at high volume; vacuum settings matter.
- No native compression. Storage per raw row is higher than TimescaleDB's
  compressed chunks.

**Revisit when any of these is measured in production** (proposed thresholds,
for the owner to confirm):

- Sustained raw ingest above about 5,000 rows a second across both tables.
- A single yearly partition above about 200 GB, or raw time-series above half
  of database size.
- A retention run no longer finishing inside its schedule interval.
- Sensor or telemetry queries over recent raw data above 3 s p95 for a week.
- Retention deletes causing vacuum to fall behind (dead tuples above 20 % of a
  partition for a week).

The first step at a threshold is monthly partitions with `DROP PARTITION`
retention; adopting TimescaleDB comes after that.

## Evidence in code

- `Infrastructure/Platform/Migrations/20260830234121_AddAnalyticsAndConnectedAgriculture.cs` - partitioned `sensor_readings` and `machinery_telemetry`, the 2026 and default partitions.
- `Infrastructure/Platform/Migrations/20260903034947_AutomateConnectedDataLifecycle.cs` - `connected.ensure_future_partitions` and `partition_maintenance_runs`.
- `src/Infrastructure/Integrations/ConnectedDataLifecycleStore.cs` - calls the function.
- `src/Worker/ConnectedDataLifecycleWorker.cs` - schedule and `PartitionYearsAhead`.
- `Infrastructure/Platform/Migrations/20260831234740_AddScheduledAnalyticsMaintenance.cs` - daily rollup tables, `retention_policies` limits and `run_due_retention` (rollup, then delete).
- `src/Domain/SensorReading/SensorReading.cs`, `src/Domain/MachineryTelemetryRecord/MachineryTelemetryRecord.cs`
- `compose.dev.yaml` - `postgis/postgis:17-3.5`, no TimescaleDB image.
- `tests/API.FunctionalTests/ConnectedDataLifecycleIntegrationTests.cs`
