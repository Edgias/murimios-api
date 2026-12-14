# 0006. Coordination and quotas: PostgreSQL leases and counters instead of Redis

- Status: Accepted (owner decision, 14 December 2026)
- Date: 2026-12-14
- Supersedes: the Redis requirement in the engineering plan.

## Context

The engineering plan put Redis in the baseline stack for map-tile caching,
permission-snapshot caching and, implicitly, fast shared counters. The code
never added Redis. Coordination between API and worker instances, and
per-tenant request quotas, run in PostgreSQL instead.

On 14 December 2026 the owner chose to stay on PostgreSQL, knowing Redis is free
to self-host. Task 25, which would have adopted Redis, was withdrawn; its number
is not reused. Hosting is one droplet ([0015](0015-hosting-single-digitalocean-droplet.md)),
so there is little to coordinate across machines for now.

## Decision

- **Work claiming uses leases in tables.** Each background queue has a
  `claim_*` SQL function that selects due rows with `FOR UPDATE SKIP LOCKED`,
  stamps a lease id and `locked_until`/`leased_until`, and returns the batch.
  Completion and failure functions require the same lease id, so a worker whose
  lease expired cannot overwrite a newer claim. Expired leases become claimable
  again. Queues using this: outbox (`messaging.claim_outbox`), webhook
  deliveries, scheduled provider ingestion, analytics projections, derived
  media and tenant migrations.
- **Mutual exclusion uses advisory locks.** `pg_advisory_xact_lock` on a hashed
  key serialises work that must not run twice at once, such as partition
  creation, credential rotation, livestock exchange submission and feed
  allocation. The lock ends with the transaction.
- **Request quotas use counters in a table.** `security.consume_request_quota`
  takes an advisory lock per tenant or API client, then increments a
  fixed-window bucket and a daily bucket in `security.request_quota_buckets`,
  and returns allow or deny with remaining counts and a retry-after. Per-tenant
  overrides come from `security.rate_limit_policies`; defaults come from
  configuration. `RequestQuotaMiddleware` calls it on the control database for
  every tenant request.
- **Caches are in process.** The only caches are small in-memory ones, such as
  the tenant database route cache (15 s by default) and provider access tokens.
  No shared cache exists. Map tiles and permission snapshots are not cached.
- No Redis client, connection string or health check exists, and none should be
  added without a new ADR.

## Consequences

- One stateful service to run, back up and secure. Leases and quota counters
  are transactional with the data they protect, which Redis could not offer.
- Each request makes one extra short write transaction for the quota check.
  At high request rates this is the first place Redis would pay for itself.
- In-process caches are per instance. With more than one API instance, route
  changes take up to the cache lifetime to reach all of them; that is
  acceptable because tenant moves are rare and guarded by a write lock.
- Nothing deletes expired rows from `security.request_quota_buckets` yet (an
  index on `bucket_end` exists for it). Add a cleanup job before traffic grows.

**Revisit when any of these is measured in production** (proposed thresholds,
for the owner to confirm):

- `consume_request_quota` above 5 ms p95, or above 10 % of database CPU.
- Sustained request rate above about 500 requests a second on the API.
- Lock waits on `request_quota_buckets` or the advisory-lock keys showing in
  slow-query logs for a week.
- Map tiles or permission checks shown by profiling to need a shared cache
  across several API instances.

## Evidence in code

- `Infrastructure/Platform/Migrations/20260829053055_AddReliableOutboxDispatch.cs` - `messaging.claim_outbox` with `FOR UPDATE SKIP LOCKED` and leases.
- `src/Infrastructure/BackgroundJobs/Messaging/PostgresOutboxStore.cs` - claim, complete and fail by lock id.
- `Infrastructure/Platform/Migrations/20260831031246_FixWebhookClaimProjectionTypes.cs` - `external_api.claim_webhook_deliveries`.
- `Infrastructure/Platform/Migrations/20260831170324_AddScheduledProviderAdapters.cs` and `src/Infrastructure/Integrations/ScheduledIngestionStore.cs` - `integrations.claim_scheduled_job`.
- `Infrastructure/Platform/Migrations/20260831234740_AddScheduledAnalyticsMaintenance.cs` - `analytics.claim_projection`.
- `Infrastructure/Platform/Migrations/20260831224825_FixTenantMigrationClaim.cs` - `enterprise.claim_tenant_migration`.
- `Infrastructure/Platform/Migrations/20260903041246_FixDerivedMediaClaimResult.cs` - `connected.claim_derived_media`.
- `Infrastructure/Platform/Migrations/20260901054356_AddIdentitySecurityAndQuotas.cs` - `security.request_quota_buckets` and `security.consume_request_quota`.
- `src/Infrastructure/Identity/RequestQuotaStore.cs`, `src/API/Infrastructure/Tenancy/RequestQuotaMiddleware.cs`, `src/Infrastructure/DependencyInjection/QuotaProtectionServiceCollectionExtensions.cs`
- `src/Application/ProviderIntegration/RotateCredential/RotateCredentialHandler.cs`, `src/Application/LivestockExchange/Submit/SubmitHandler.cs` - advisory locks in handlers.
- `src/Infrastructure/Data/Enterprise/TenantDatabaseRouting.cs` - in-process route cache.
- `tests/Infrastructure.IntegrationTests/OutboxDispatcherTests.cs`
