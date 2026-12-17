# Deploying MurimiOS to a DigitalOcean droplet

Owner decision, 14 December 2026: the platform runs on one DigitalOcean droplet
(task 22). This runbook covers sizing, first-time setup, releases, rollback, backup and
restore, secrets and the Data Protection key ring, and the limits of a single droplet.
Everything it refers to is in `deploy/` and `.github/workflows/release.yml`.

## Topology

One droplet runs one Docker Compose project (`deploy/compose.prod.yaml`):

| Service | Image | Role |
| --- | --- | --- |
| `caddy` | `caddy:2.10` | The only container with published ports (80, 443 TCP and UDP). Obtains and renews Let's Encrypt certificates, redirects HTTP to HTTPS, adds HSTS, proxies to the API. Hides `/health` and `/health/ready` from the internet. |
| `api` | `ghcr.io/edgias/murimios-api/api:<tag>` | ASP.NET Core API on port 8080 inside the network. Runs as non-root uid 1654 and connects as `murimios_app` (row-level security applies). |
| `worker` | `.../worker:<tag>` | Outbox, webhooks, email, ingestion, analytics, lifecycle and tenant migration jobs. Same restricted role. |
| `migrate` | `.../migrator:<tag>` | One-off EF Core migration bundle, run as the owner role `murimios` before the API and Worker start. A failure stops the release. |
| `postgres` | `postgis/postgis:17-3.5` | Database. Not reachable from outside the droplet. |
| `rabbitmq` | `rabbitmq:4.1` | Integration event broker. |
| `clamav` | `clamav/clamav:1.4` | Upload malware scanning (required outside Development). |
| `backup`, `restore` | `.../backup:<tag>` | On demand only (`ops` profile): encrypted logical backups to Spaces and restores. |

Named volumes: `postgres-data`, `rabbitmq-data`, `clamav-db`, `caddy-data`, `caddy-config`,
`keys` (Data Protection key ring, mounted by both API and Worker), `tenant-migrations`
(Worker only: the code reads tenant migration artifacts in the Worker alone), and media
staging volumes. Media objects go to DigitalOcean Spaces through the existing S3 settings.

Health: the API image probes `/health/ready` (PostgreSQL must answer; RabbitMQ, outbox,
media storage and ClamAV problems report Degraded, which still counts as up). The Worker
has no HTTP endpoint, so it writes a heartbeat file after each successful database round
trip (`Heartbeat:FilePath`, set in the image) and its health check fails when the file is
older than two minutes.

## Region

DigitalOcean has no African region (checked 15 December 2026 against
[its regional availability page](https://docs.digitalocean.com/platform/regional-availability/):
New York, San Francisco, Toronto, Atlanta, Richmond, Kansas City, Memphis, London,
Amsterdam, Frankfurt, Bangalore, Singapore and Sydney). EU personal data is the binding
constraint for the launch markets, so **use Frankfurt (`fra1`)** or Amsterdam (`ams3`) for
the droplet and the media Space. Both have Spaces. Read Zambia's data localisation finding in
[`docs/markets/africa/zambia.md`](markets/africa/zambia.md) before onboarding Zambian
tenants: no DigitalOcean region satisfies an in-country requirement. Put the backup Space in the
other EU region (`ams3` when the droplet is in `fra1`) so a regional outage does not take
the backups with it.

## Sizing

Measured on the local compose stack with a seeded dataset (20 tenants, 400 farms,
20,000 animals): ClamAV holds about 950 MB of signatures and briefly needs roughly twice
that while reloading them; the API idles at about 150 MB, RabbitMQ about 80 MB, Caddy and
the Worker under 50 MB each, PostgreSQL grows with the working set.

| Stage | Droplet | Notes |
| --- | --- | --- |
| Pilot, a handful of tenants | 4 GB RAM / 2 vCPU, 80 GB disk | Works with the 2 GB swap file `setup.sh` creates. ClamAV reloads are the tightest moment. |
| Launch | 8 GB RAM / 4 vCPU (General Purpose or CPU-Optimized), 160 GB disk | Recommended starting point. Leaves PostgreSQL 3 to 4 GB of page cache. |
| Growth | Resize the droplet vertically first | Resize takes the droplet offline for a few minutes. |

Move PostgreSQL to DigitalOcean Managed PostgreSQL when any of these is true: the database
passes roughly 50 GB or restore time passes your recovery-time target; you need a recovery
point under the backup interval (managed databases give point-in-time recovery); you need
a standby for failover; or database load forces a droplet size bigger than the rest of the
stack needs. The application only needs the connection strings changed; the
`murimios_app` role, its grants and the PostGIS extension must be created on the managed
cluster first.

## First-time setup

You need: a DigitalOcean account, a domain you control, an SMTP account (account
confirmation and invitation emails depend on it), and a machine with `gpg` for the backup
key. MurimiOS hosts its own accounts (ASP.NET Core Identity, [authentication](authentication.md));
an external OpenID Connect issuer is optional (`AUTH_AUTHORITY`).

1. **Spaces.** Create two Spaces buckets: `murimios-media` in the droplet's region and
   `murimios-backups` in the other EU region. Create two Spaces access keys, one limited to
   each bucket. Enable versioning on the backup bucket if you want protection against
   deletion by a compromised key.
2. **Backup key pair** (on your own machine, not the droplet):
   ```bash
   gpg --quick-gen-key "MurimiOS backups" ed25519 cert never
   gpg --quick-add-key <fingerprint> cv25519 encr never
   gpg --armor --export <fingerprint> > backup-public.asc
   gpg --armor --export-secret-keys <fingerprint> > backup-private.asc
   ```
   Keep `backup-private.asc` and its passphrase offline (password manager plus a second
   copy). The droplet only ever holds the public key, so a compromised droplet cannot read
   old backups. Without the private key no backup can be restored.
3. **Droplet.** Create an Ubuntu 24.04 LTS droplet in `fra1` with your SSH key and
   monitoring enabled. Paste `deploy/droplet/setup.sh` into User Data with
   `DEPLOY_SSH_PUBLIC_KEY="ssh-ed25519 ..."` set at its top (or copy it over and run it as
   root with that variable exported). Generate that key pair for GitHub Actions only.
   Optionally add a DigitalOcean Cloud Firewall with the same rules (22, 80, 443) as a
   second layer; restrict 22 to your own addresses if they are stable.
4. **DNS.** Point an A (and AAAA) record for the API name, e.g. `api.example.com`, at the
   droplet. Caddy cannot get a certificate until it resolves.
5. **Configuration.** As the deploy user on the droplet, create
   `/opt/murimios/deploy/.env` from `deploy/.env.example` (`chmod 600`). Generate
   passwords with `openssl rand -hex 32` and the signing key with `openssl rand -base64 48`.
   Copy `backup-public.asc` to `/opt/murimios/deploy/backup-public.asc`.
6. **GitHub.** In the repository settings create the `production` environment with
   yourself as required reviewer, and add the secrets `DEPLOY_HOST`, `DEPLOY_USER`
   (`deploy`), `DEPLOY_SSH_KEY` (the private key from step 3) and `DEPLOY_KNOWN_HOSTS`
   (`ssh-keyscan -t ed25519 <droplet ip>`, checked against the droplet console).
7. **First release.** Push a tag, e.g. `git tag v0.1.0 && git push origin v0.1.0`, and
   approve the deploy job. The first start initialises PostgreSQL (restricted role,
   schemas, grants, then the real `murimios_app` password), applies every migration and
   starts the stack.
8. **Backups on.** `sudo systemctl enable --now murimios-backup.timer`, then take one by
   hand (`/opt/murimios/deploy/scripts/backup.sh`) and check it appears in the backup
   bucket. Do a restore drill (below) within the first week.
9. **First operator and tenant.** Register the address you put in
   `PLATFORM_OPERATOR_EMAIL` (`POST /api/v1/auth/register`), confirm it from the email,
   sign in and enrol TOTP. Then provision a tenant and invite its first owner as described
   in [authentication, "First owner of a new tenant"](authentication.md).

## Releases

A tag matching `v*.*.*` starts `.github/workflows/release.yml`:

1. Builds `api`, `worker`, `migrator` and `backup` images for linux/amd64 with SBOM and
   provenance, and pushes them to GHCR as `:<tag>` and `:sha-<commit>`.
2. Waits for approval on the `production` environment.
3. Copies `deploy/` and `docker/postgres/init/` to `/opt/murimios` (never touching `.env`
   or `backup-public.asc`), logs the droplet in to GHCR with the job's short-lived token,
   and runs `deploy/scripts/deploy.sh <tag>`, which:
   - writes the new tag into `.env`, pulls the images;
   - takes a pre-release backup;
   - runs the migrator (platform migrations, then Identity account migrations, each with
     its own history table); **on failure it restores the previous tag in `.env` and stops**
     (the running containers were never touched);
   - starts the new containers with `docker compose up --wait`, which waits for the API
     and Worker health checks; **if they are not healthy within 5 minutes it puts the
     previous tag back and starts that again.**

To redeploy an existing tag, run the workflow by hand with the `tag` input.

Rehearsed locally on 15 December 2026: a good release went healthy in 18 s; a release
whose API never became healthy was rolled back to the previous tag automatically
(1 min 47 s including the 90 s health timeout used in the rehearsal); a release whose
migrator could not log in was aborted before anything restarted.

## Rollback

- **Automatic:** see above. Check `deploy.sh` output in the workflow log.
- **Manual, no schema change in the bad release:** on the droplet,
  `cd /opt/murimios/deploy && scripts/deploy.sh "$(cat .previous-tag)"`.
- **The bad release applied migrations:** migrations are forward-only. Rolling back the
  images works only when the older code tolerates the newer schema (additive changes do).
  Otherwise restore the pre-release backup that `deploy.sh` took (the newest archive
  before the release time) with `scripts/restore.sh`, then deploy the previous tag.
  Write migrations as expand-then-contract so this stays rare.

## Backups and restore

`scripts/backup.sh` (every 6 hours from the systemd timer, and before every release) runs
the `backup` container, which:

- takes `pg_dump --format=custom --compress=6` of the `murimios` database as the owner;
- adds a tarball of the Data Protection key ring and a manifest with SHA-256 sums, the
  server version and the latest applied migration;
- encrypts the bundle with the public backup key (gpg) and uploads it to the backup Space
  with rclone, checks the uploaded size, then deletes archives older than
  `BACKUP_RETENTION_DAYS` (35 by default).

**Recovery point.** There is no WAL archiving. The recovery point is the last successful
backup, so up to 6 hours of data can be lost (or up to the interval you set with
`BACKUP_SCHEDULE` in `setup.sh`). Adding continuous WAL archiving (for example wal-g to
Spaces) or moving to Managed PostgreSQL with point-in-time recovery is the way to shrink
it; both are out of scope for task 22. Media objects are not in these archives; Spaces
stores them separately, so enable versioning on the media bucket if you need protection
against deletion.

**Restore.** Copy the private key to the droplet for the duration only, then:

```bash
cd /opt/murimios/deploy
scripts/restore.sh latest /path/to/backup-private.asc      # or an archive name from:
docker compose -f compose.prod.yaml --profile ops run --rm restore list
shred -u /path/to/backup-private.asc
```

`restore.sh` stops Caddy, the API and the Worker, downloads and decrypts the archive,
verifies the checksums, drops and recreates the database, restores it, re-grants
`CONNECT` to `murimios_app`, replaces the key ring, then starts everything (the migrator
reapplies any migrations newer than the archive) and waits for health.

To restore onto a new droplet: do first-time setup steps 3 to 6, start the stack once with
the same tag as the archive's release so the volumes exist, then run `restore.sh`. The
`.env` passwords may differ from the old droplet's, except that `POSTGRES_APP_PASSWORD`
must match the role password in the new database (it is created at first start, so it does).

### Restore drill, 15 December 2026

Executed locally against the production compose file with the local overlay (S3 gateway
standing in for Spaces), on a 4 vCPU / 16 GB container host, with seed data from
`tools/SeedData` (20 tenants x 20 farms x 10 fields x 50 animals; 49 MB database).

1. Recorded state: `20000 subjects, 4000 fields, 400 farms, 4000 crop zones`, key ring
   file `key-ed90a216-...xml` with SHA-256 `6520ba98...0261`.
2. Backup (1.4 s end to end):
   ```text
   2026-12-15T20:21:11Z dumping database murimios on postgres
   2026-12-15T20:21:12Z encrypted archive murimios-20261215T202111Z.tar.gpg is 3021688 bytes; uploading
   2026-12-15T20:21:12Z pruning archives older than 35 days
   2026-12-15T20:21:12Z backup complete: murimios-20261215T202111Z.tar.gpg (3021688 bytes, 1s)
   ```
3. Disaster: `docker compose down`, then deleted the `postgres-data` and `keys` volumes.
   Started the stack again: a fresh database was initialised and migrated and a new key
   ring generated (`0 subjects, 0 fields, 0 farms, 0 crop zones`).
4. Restore:
   ```text
   == stopping public traffic, API and Worker
   == restoring latest
   2026-12-15T20:21:54Z downloading murimios-20261215T202111Z.tar.gpg
   database.dump: OK
   keys.tar.gz: OK
   2026-12-15T20:21:54Z manifest: created_utc=20261215T202111Z server_version=17.5 (Debian 17.5-1.pgdg110+1) latest_migration=20261215001037_AddNotificationDeliveries ...
   2026-12-15T20:21:54Z replacing database murimios
   DROP DATABASE
   CREATE DATABASE
   GRANT
   2026-12-15T20:21:57Z restoring Data Protection key ring
   2026-12-15T20:21:57Z restore complete: murimios-20261215T202111Z.tar.gpg, migration 20261215001037_AddNotificationDeliveries; download+decrypt 0s, database 3s, total 3s
   == starting API, Worker and Caddy (waits for health checks)
   == restore finished: stop 1s, restore 3s, start and healthy 12s, total 16s
   ```
5. Verified: `20000 subjects, 4000 fields, 400 farms, 4000 crop zones`; both API and
   Worker see the original key file with the same SHA-256; all services healthy.

Recovery time is dominated by download and `pg_restore`, which scale with database size;
16 s for 49 MB says little about a production database. Repeat the drill quarterly on a
scratch droplet against a real archive and record the timings here.

## Secrets and the Data Protection key ring

- All secrets live in `/opt/murimios/deploy/.env` on the droplet (mode 600, owned by the
  deploy user) and in GitHub environment secrets for the deploy connection. Nothing secret
  is committed; `deploy/.gitignore` excludes `.env` and the backup key.
- The API and Worker never receive the owner password. Only `migrate` and `backup` do.
- Production startup checks fail closed and were not weakened: the API refuses to start
  with weak account settings (password length, lockout, unconfirmed email), an external
  authority that is not HTTPS, a missing or short audit-pack signing key or missing S3
  credentials; the Worker refuses to start without an SMTP host, a from address and
  TLS (`StartTls` or `SslOnConnect`).
- **Key ring.** ASP.NET Core Data Protection keys protect access and refresh tokens,
  integration credentials, queued email payloads and tenant migration artifacts. Losing
  the ring signs every user out. API and Worker share the `keys` volume
  (application name `MurimiOS`); if they ever had different rings, the Worker could not
  decrypt what the API queued. The keys are stored unencrypted inside the volume (the
  Worker logs a warning about this at start); the volume is readable only by root and uid
  1654, and every backup carries an encrypted copy. Losing the ring without a backup makes
  stored integration credentials unreadable, so restore keys and database together.
- **Rotation.** `POSTGRES_APP_PASSWORD`: run
  `ALTER ROLE murimios_app PASSWORD '<new>'` as the owner, update `.env`, then
  `docker compose -f compose.prod.yaml up -d api worker`. RabbitMQ: change it with
  `rabbitmqctl change_password`, then update `.env` and restart. Signing key: add the old
  key under `ComplianceAuditPacks:VerificationKeys` before switching so old packs still
  verify. SMTP, Spaces and Stripe keys: update `.env` and restart the affected service
  (Stripe secret key and webhook signing secret go to both API and Worker; see
  [payments.md](payments.md)).

## Observability

Container logs go to Docker's json-file driver, rotated at 20 MB x 5 files per container
(set both in the compose file and in the daemon by `setup.sh`). Read them with
`docker compose -f compose.prod.yaml logs -f api worker`. Set `OTLP_ENDPOINT` to send
traces, metrics and logs to any OTLP collector; choosing a vendor is out of scope. Turn on
DigitalOcean monitoring alerts for CPU, memory and disk, and an uptime check on
`https://<domain>/health/live`. Readiness detail stays on the droplet:

```bash
docker compose -f compose.prod.yaml exec api bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080; printf "GET /health/ready HTTP/1.0\r\n\r\n" >&3; cat <&3'
```

## What one droplet does not give you

- **No failover.** A droplet, region or Docker failure is an outage until the droplet is
  repaired or a new one is restored. Recovery time equals restore time plus setup.
- **No second region.** All tenants share one EU region. Data residency outside the EU
  (including in-country rules in Africa) is not met by this topology.
- **No point-in-time recovery.** Recovery point is the backup interval (6 hours).
- **Planned downtime.** Releases restart the API (seconds); droplet resizes and kernel
  reboots take minutes.
- **One machine's capacity.** Scale is vertical only.

## Run the production stack locally

Validates the production compose file without cloud resources: a local S3 gateway stands
in for Spaces and Caddy uses its internal certificate authority.

```bash
cd deploy
cp local.env.example local.env
gpg --quick-gen-key ... && gpg --armor --export ... > backup-public.asc   # throwaway key
docker compose -f compose.prod.yaml -f compose.local.yaml --env-file local.env build
docker compose -f compose.prod.yaml -f compose.local.yaml --env-file local.env up -d --wait
curl -k https://localhost/health/live          # 200
curl -k https://localhost/health/ready         # 404 from Caddy by design
```

`local.env.example` sets `MURIMIOS_TLS=internal`, no external identity authority and an
SMTP host that is never contacted unless something queues email (registration does).
