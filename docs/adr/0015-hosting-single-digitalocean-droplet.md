# 0015. Hosting: a single DigitalOcean droplet

- Status: Accepted, implemented (owner decision, 14 December 2026).
  Implementation is [task 22](../tasks/22-digitalocean-deployment.md); runbook in
  [docs/deployment.md](../deployment.md).
- Date: 2026-12-14

## Context

Nothing is deployed yet and the repository has no production images,
infrastructure code or release workflow. The engineering plan assumed a
cloud-native stack. MurimiOS is pre-revenue, so cost and operational simplicity
matter more than elastic scale. The runtime needs the API and Worker hosts,
PostgreSQL 17 with PostGIS, RabbitMQ, S3-compatible object storage, ClamAV for
upload scanning outside Development, and an OTLP endpoint.

## Decision

- Run everything on **one DigitalOcean droplet** with Docker Compose: API,
  Worker, PostgreSQL with PostGIS, RabbitMQ, ClamAV and a reverse proxy that
  handles TLS. Only ports 80 and 443 are public.
- **Media** goes to DigitalOcean Spaces through the existing S3 adapter.
- **Backups**: scheduled, encrypted logical backups to a Spaces bucket with
  retention, and a restore drill that has actually been run.
- **Releases** are built in CI, pushed to a container registry and deployed by
  a gated workflow that runs migrations first and rolls back on a failed health
  check.
- **Region**: an EU region (Frankfurt or Amsterdam), recommended because EU
  personal data is the strictest constraint among the launch markets
  ([0016](0016-launch-markets.md)). DigitalOcean had no African region when this
  was written.
- No Kubernetes, no managed database and no second region for now.

## Consequences

- Low fixed cost and one machine to understand. PostgreSQL-only coordination
  ([0005](0005-time-series-postgresql-partitions.md),
  [0006](0006-coordination-and-quotas-in-postgresql.md)) fits this well.
- **No failover.** If the droplet fails, the service is down until it is
  rebuilt and restored; recovery time equals restore time, and the recovery
  point is the last backup unless WAL archiving is added.
- **One region is one jurisdiction.** US and African customers' data is stored
  in the EU. Whether any of them need in-country storage is undecided. The
  dedicated-database placement in [0002](0002-tenant-isolation.md) (with a
  region and residency country per tenant) is the mechanism if they do, but it
  needs a second database host.
- Analytics and operational traffic share one machine; see the thresholds in
  [0009](0009-analytics-warehouse-in-postgresql.md).
- **Revisit** when any of these holds: an availability commitment to customers
  that a single machine cannot meet; restore time longer than the business can
  accept; sustained CPU or memory above about 70 % after resizing the droplet;
  a contract that requires data in a region other than the EU. The first step
  is usually moving PostgreSQL to a managed database, before any orchestration.

## Evidence in code

- `deploy/compose.prod.yaml`, `deploy/Dockerfile`, `deploy/caddy/Caddyfile` - the production stack (task 22).
- `deploy/backup/`, `deploy/scripts/` - encrypted backups, restore and the gated deploy script.
- `.github/workflows/release.yml` - image build and approved deploy over SSH.
- `deploy/droplet/setup.sh` - firewall, SSH keys only, unattended security updates, Docker log rotation.
- `compose.dev.yaml` - the service set the production compose will mirror (PostGIS, RabbitMQ, MinIO for S3).
- `src/Infrastructure/Storage/LocalMediaStorage.cs` - `S3MediaStorage` and `S3MediaStorageOptions`.
- `src/Infrastructure/Storage/MediaMalwareScanning.cs` - ClamAV scanning.
- `src/Infrastructure/Observability/ObservabilityExtensions.cs`, `src/Infrastructure/Observability/PlatformHealthChecks.cs` - OTLP export and health checks.
- `src/API/Program.cs` - readiness checks for PostgreSQL, outbox, RabbitMQ and media storage.
- `docker/postgres/init/10-app-role.sql` - the restricted `murimios_app` role.
- `src/Domain/TenantPlacement/TenantPlacement.cs` - region and residency country per tenant.
