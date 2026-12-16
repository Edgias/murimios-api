#!/bin/bash
# Restore the database and Data Protection key ring from an encrypted backup archive.
#   scripts/restore.sh <archive name|latest> <path to backup private key (.asc)>
# Stops Caddy, API and Worker, replaces the database, then starts them again and waits for
# health. Migrations newer than the archive are reapplied by the migrate step on start.
# Set COMPOSE to override the compose command (for example to add compose.local.yaml).
set -euo pipefail
cd "$(dirname "$0")/.."
archive="${1:?usage: restore.sh <archive|latest> <private key file>}"
key="$(realpath "${2:?usage: restore.sh <archive|latest> <private key file>}")"
[ -r "$key" ] || { echo "cannot read $key" >&2; exit 1; }
COMPOSE="${COMPOSE:-docker compose -f compose.prod.yaml}"

t0=$(date +%s)
echo "== stopping public traffic, API and Worker"
$COMPOSE stop caddy api worker
t1=$(date +%s)
echo "== restoring $archive"
RESTORE_PRIVATE_KEY_FILE="$key" $COMPOSE --profile ops run --rm restore restore "$archive"
t2=$(date +%s)
echo "== starting API, Worker and Caddy (waits for health checks)"
$COMPOSE up -d --wait --wait-timeout 300 api worker caddy
t3=$(date +%s)
echo "== restore finished: stop $((t1 - t0))s, restore $((t2 - t1))s, start and healthy $((t3 - t2))s, total $((t3 - t0))s"
