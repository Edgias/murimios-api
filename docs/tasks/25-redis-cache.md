# 25. Redis-compatible cache and rate limiting

Size: M. Migration: no. Depends on: 01, 22.
**Confirm with the owner before starting** (see the index).

Owner decision, 14 December 2026: use Redis if it is free. Redis 8 and later
are available under the AGPLv3 open-source licence, and Valkey, the Linux
Foundation fork, is BSD-licensed and wire-compatible. Both cost nothing to run
on the droplet. Use Valkey unless there is a reason not to; its licence carries
no obligations for a hosted product.

## Goal

Request quotas, route and entitlement lookups and other hot read paths use a
Redis-compatible store, with PostgreSQL remaining the source of truth and the
system still working, more slowly, when the cache is down.

## Context

- Quotas and rate limits are counted in PostgreSQL today
  (`IRequestQuotaStore`, `RequestQuotaMiddleware`), which keeps limits correct
  across API instances at the cost of a database write per request.
- `TenantDatabaseRouteResolver` keeps a per-process route cache with explicit
  invalidation. Worker leases use `SKIP LOCKED` in PostgreSQL.
- First step is measurement: profile which lookups actually cost time under the
  existing load test before caching anything.

## Requirements

1. An Application-level cache port and a Redis-protocol implementation in
   Infrastructure, plus an in-memory implementation for tests and Development.
   Selected by configuration; absent configuration means today's behaviour.
2. Rate limiting and quota windows use atomic counters in the cache, with daily
   quota totals still persisted to PostgreSQL periodically so usage metering
   and billing stay correct.
3. Fail-safe behaviour is explicit per use: quotas fall back to the PostgreSQL
   store when the cache is unreachable; they never fail open silently.
4. Cached tenant routes, entitlements and membership lookups have short
   lifetimes and are invalidated on change across instances through the cache's
   publish and subscribe or an equivalent.
5. Keys are namespaced by tenant. No personal data or secrets in cache values.
6. Worker leases and the outbox stay in PostgreSQL. Do not move coordination
   that needs transactional guarantees.
7. Add the service to `compose.dev.yaml`, CI and the production compose file,
   with a password and no public port.

## Tests

- Port contract tests against the in-memory implementation.
- Quota correctness across two simulated instances; cache outage fallback.
- Invalidation: a placement or entitlement change is seen by a second instance.

## Acceptance criteria

- The load test shows the measured before and after for request latency and
  database writes per request; if there is no meaningful gain, say so and
  recommend not merging.
- ADR 6 in `docs/adr/` updated with the outcome; gap audit "Time-series/cache"
  row and `status.json` D013 updated.
