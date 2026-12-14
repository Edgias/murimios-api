# 24. TimescaleDB for sensor and telemetry data

Size: L. Migration: yes. Depends on: 01, 07, 22.
**Confirm with the owner before starting** (see the index).

Owner decision, 14 December 2026: use TimescaleDB and Redis if they are free,
otherwise stay on PostgreSQL. TimescaleDB Community Edition is free to run on
your own server under the Tiger Data (Timescale) licence, which only forbids
offering it to others as a database service. It is not available with all
features on DigitalOcean's managed PostgreSQL, which matters only if the
database later moves off the droplet.

## Goal

Sensor readings and machinery telemetry are stored in TimescaleDB hypertables
with compression and retention policies, replacing the hand-built range
partitions, with no loss of data or change to the API.

## Context

- Today: native PostgreSQL range partitions created ahead of time by
  `ConnectedDataLifecycleWorker` through
  `src/Infrastructure/Integrations/ConnectedDataLifecycleStore.cs`, with
  rollups and retention in the same worker. Migrations
  `AddRealTimeFieldIntelligence` and the connected-data ones define the tables.
- The database image is `postgis/postgis:17-3.5`. PostGIS and TimescaleDB must
  both be present; choose an image that ships both and pin it in
  `compose.dev.yaml`, CI and the production compose file.
- Row-level security is forced on these tables. Verify how hypertables,
  compressed chunks and continuous aggregates interact with row-level security
  in the current TimescaleDB version before designing; this is the main risk.

## Requirements

1. A new migration enables the extension and converts the reading and
   telemetry tables to hypertables in place, preserving existing rows, indexes,
   policies and grants. Old migrations are not edited.
2. Compression and retention move to TimescaleDB policies driven by the same
   tenant retention settings that exist now. Legal holds still block deletion.
3. Existing rollups become continuous aggregates only if tenant isolation is
   provably preserved; otherwise keep the current rollup tables.
4. The partition pre-creation code path is removed or reduced to a no-op, and
   the worker keeps its other lifecycle duties (derived media, map layers).
5. Query endpoints return identical results before and after for the same data.
6. A documented rollback: how to return to plain tables if needed.

## Tests

- Database tests proving tenant isolation on hypertables, compressed chunks and
  any continuous aggregate, as the restricted role.
- Before and after query equivalence on seeded data.
- Retention and legal-hold behaviour.

## Acceptance criteria

- Migration applies to a database containing data and to an empty one.
- A short benchmark note compares insert and range-query timings before and
  after on a stated data volume.
- ADR 5 in `docs/adr/` updated to Accepted with the outcome; gap audit
  "Time-series/cache" row and `status.json` D013 updated.
