# 22. DigitalOcean droplet deployment

Size: L. Migration: no. Depends on: 02, 05.

Owner decision, 14 December 2026: the platform runs on a DigitalOcean droplet.

## Goal

Everything needed to run MurimiOS on one droplet is in the repository: images,
a production compose file, TLS, backups with a tested restore, and a release
workflow. The owner can stand up a new droplet by following one runbook.

## Context

- Hosts: `src/API` (ASP.NET Core) and `src/Worker`. Both need the shared Data
  Protection key ring and, for tenant migration, a shared artifact directory.
- Dependencies today: PostgreSQL 17 with PostGIS, RabbitMQ, S3-compatible
  object storage (the code already speaks S3 through `S3MediaStorage`),
  ClamAV for upload scanning outside Development, an OTLP endpoint for
  telemetry. See `compose.dev.yaml`, `README.md` and both `appsettings.json`.
- The API and Worker run as the restricted `murimios_app` role; migrations run
  as the owner role. `docker/postgres/init/10-app-role.sql` bootstraps roles.
- Launch markets are the USA, the EU and Africa. One droplet means one region.
  EU personal data is the constraint that matters most: recommend an EU region
  (Frankfurt or Amsterdam) and say so in the runbook. DigitalOcean has no
  African region at the time of writing; confirm on its site.

## Deliverables

1. Multi-stage `Dockerfile`s for API and Worker on the official .NET 11 runtime
   images, running as a non-root user, with health checks.
2. `deploy/compose.prod.yaml`: API, Worker, PostgreSQL with PostGIS, RabbitMQ,
   ClamAV and a reverse proxy that obtains and renews TLS certificates
   automatically (Caddy is the simplest fit). Only ports 80 and 443 are
   published. Named volumes for database, broker, keys and migration artifacts.
   Media goes to DigitalOcean Spaces through the existing S3 settings.
3. Configuration through an env file that is not committed, with a committed
   `deploy/.env.example` listing every required setting. Production startup
   checks already fail closed; do not weaken them.
4. A migration step that runs as a one-off container before the new API
   starts, using the owner role, and aborts the release on failure.
5. Backups: a scheduled job that takes a compressed logical backup, encrypts
   it and uploads it to a Spaces bucket with retention, plus WAL archiving or a
   documented statement of the recovery point without it. A restore script and
   a written restore drill that was actually executed locally against the
   compose stack, with timings.
6. `.github/workflows/release.yml`: on a version tag, build and push images to
   GitHub Container Registry, then deploy over SSH to the droplet (pull, run
   migrations, restart with health-check gating, roll back to the previous
   image tag on failure). Secrets come from GitHub environment secrets. The
   deploy job requires manual approval through a protected environment.
7. Droplet hardening script or cloud-init: firewall allowing 22, 80 and 443,
   SSH keys only, unattended security updates, Docker log rotation.
8. `docs/deployment.md`: sizing guidance, first-time setup, release, rollback,
   backup and restore, key-ring and secret handling, and what a single droplet
   does not give (no failover; recovery time equals restore time).

## Scope limits

- Do not create cloud resources, DNS records or secrets, and do not run the
  release workflow against a real host. Validate by running the production
  compose file locally with a self-signed or internal certificate.
- No Kubernetes, no managed database, no multi-region. Note in the runbook the
  point at which moving PostgreSQL to a managed service becomes worthwhile.
- Observability: ship logs and OTLP to a configurable endpoint; choosing a
  vendor is out of scope.

## Acceptance criteria

- `docker compose -f deploy/compose.prod.yaml up` on a clean machine yields a
  healthy API and Worker over HTTPS, as the restricted database role.
- The restore drill is documented with real output.
- Gap audit "Operations" and "Enterprise" rows and `status.json` D023 and D026
  updated, with failover and second-region work stated as not provided by this
  topology.
