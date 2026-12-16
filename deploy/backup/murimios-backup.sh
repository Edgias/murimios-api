#!/bin/bash
# murimios-backup backup            dump, encrypt, upload, prune
# murimios-backup list              list archives in the bucket
# murimios-backup restore <name|latest>
#                                   download, decrypt, verify, replace the database and key ring
#
# Archive: <prefix>/murimios-<UTC timestamp>.tar.gpg containing
#   database.dump   pg_dump custom format (compressed)
#   keys.tar.gz     ASP.NET Core Data Protection key ring shared by API and Worker
#   manifest.txt    sha256 sums, server version, latest applied migration
# Encrypted to BACKUP_GPG_PUBLIC_KEY_FILE (public key only on the droplet); restore needs
# the private key, mounted at BACKUP_GPG_PRIVATE_KEY_FILE only for the duration of a restore.
set -euo pipefail

log() { printf '%s %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*" >&2; }
die() { log "ERROR: $*"; exit 1; }

: "${PGHOST:?}" "${PGDATABASE:?}" "${PGUSER:?}" "${PGPASSWORD:?}"
: "${BACKUP_S3_ENDPOINT:?}" "${BACKUP_S3_BUCKET:?}" "${BACKUP_S3_ACCESS_KEY:?}" "${BACKUP_S3_SECRET_KEY:?}"
BACKUP_PREFIX="${BACKUP_PREFIX:-murimios}"
BACKUP_RETENTION_DAYS="${BACKUP_RETENTION_DAYS:-35}"
KEY_DIR="${BACKUP_KEY_DIR:-/backup-source/keys}"
WORK="$(mktemp -d /tmp/murimios-backup.XXXXXX)"
trap 'rm -rf "$WORK"' EXIT

export RCLONE_CONFIG=/dev/null
export RCLONE_CONFIG_REMOTE_TYPE=s3
export RCLONE_CONFIG_REMOTE_PROVIDER="${BACKUP_S3_PROVIDER:-DigitalOcean}"
export RCLONE_CONFIG_REMOTE_ENDPOINT="$BACKUP_S3_ENDPOINT"
export RCLONE_CONFIG_REMOTE_ACCESS_KEY_ID="$BACKUP_S3_ACCESS_KEY"
export RCLONE_CONFIG_REMOTE_SECRET_ACCESS_KEY="$BACKUP_S3_SECRET_KEY"
export RCLONE_CONFIG_REMOTE_REGION="${BACKUP_S3_REGION:-us-east-1}"
export RCLONE_CONFIG_REMOTE_ACL=private
export RCLONE_CONFIG_REMOTE_NO_CHECK_BUCKET=true
REMOTE="remote:${BACKUP_S3_BUCKET}/${BACKUP_PREFIX}"
export GNUPGHOME="$WORK/gnupg"; mkdir -m 0700 "$GNUPGHOME"

latest_migration() {
  psql -XAtq -c 'SELECT migration_id FROM public."__EFMigrationsHistory" ORDER BY migration_id DESC LIMIT 1' 2>/dev/null || echo unknown
}

do_backup() {
  local pub="${BACKUP_GPG_PUBLIC_KEY_FILE:-/run/murimios/backup-public.asc}"
  [ -r "$pub" ] || die "public key $pub not readable"
  gpg --batch --quiet --import "$pub"
  local fpr; fpr="$(gpg --batch --with-colons --list-keys | awk -F: '/^fpr:/ {print $10; exit}')"
  [ -n "$fpr" ] || die "no key found in $pub"

  local stamp name start; stamp="$(date -u +%Y%m%dT%H%M%SZ)"; name="murimios-${stamp}.tar.gpg"; start=$SECONDS
  mkdir "$WORK/archive"
  log "dumping database ${PGDATABASE} on ${PGHOST}"
  pg_dump --format=custom --compress=6 --file="$WORK/archive/database.dump"
  if [ -d "$KEY_DIR" ]; then
    tar -C "$KEY_DIR" -czf "$WORK/archive/keys.tar.gz" .
  else
    die "key ring directory $KEY_DIR missing; refusing to take a backup without it"
  fi
  {
    echo "created_utc=${stamp}"
    echo "server_version=$(psql -XAtq -c 'SHOW server_version')"
    echo "latest_migration=$(latest_migration)"
    (cd "$WORK/archive" && sha256sum database.dump keys.tar.gz)
  } > "$WORK/archive/manifest.txt"
  tar -C "$WORK/archive" -cf - manifest.txt database.dump keys.tar.gz \
    | gpg --batch --yes --trust-model always --compress-algo none --recipient "$fpr" --encrypt --output "$WORK/$name"
  local size; size="$(stat -c %s "$WORK/$name")"
  log "encrypted archive $name is $size bytes; uploading"
  rclone copyto --s3-no-check-bucket "$WORK/$name" "$REMOTE/$name"
  local remote_size; remote_size="$(rclone size --json "$REMOTE/$name" | sed -n 's/.*"bytes":\([0-9]*\).*/\1/p')"
  [ "$remote_size" = "$size" ] || die "uploaded size $remote_size does not match local size $size"
  log "pruning archives older than ${BACKUP_RETENTION_DAYS} days"
  rclone delete --min-age "${BACKUP_RETENTION_DAYS}d" --include 'murimios-*.tar.gpg' "$REMOTE"
  log "backup complete: $name ($size bytes, $((SECONDS - start))s)"
}

do_list() { rclone lsl --include 'murimios-*.tar.gpg' "$REMOTE" | sort -k2,3; }

do_restore() {
  local wanted="${1:-}"; [ -n "$wanted" ] || die "usage: restore <archive name|latest>"
  local priv="${BACKUP_GPG_PRIVATE_KEY_FILE:-/run/murimios/backup-private.asc}"
  [ -r "$priv" ] || die "private key $priv not readable (mount it only for the restore)"
  [ -w "$KEY_DIR" ] || die "key ring directory $KEY_DIR must be mounted read-write for a restore"
  local start=$SECONDS
  if [ "$wanted" = latest ]; then
    wanted="$(rclone lsf --include 'murimios-*.tar.gpg' "$REMOTE" | sort | tail -n1)"
    [ -n "$wanted" ] || die "no archives under $REMOTE"
  fi
  log "downloading $wanted"
  rclone copyto "$REMOTE/$wanted" "$WORK/$wanted"
  gpg --batch --quiet --import "$priv"
  mkdir "$WORK/archive"
  gpg --batch --quiet --decrypt "$WORK/$wanted" | tar -C "$WORK/archive" -xf -
  (cd "$WORK/archive" && sed -n '/  /p' manifest.txt | sha256sum -c -) || die "checksum mismatch"
  log "manifest: $(tr '\n' ' ' < "$WORK/archive/manifest.txt")"
  local fetched=$SECONDS

  log "replacing database ${PGDATABASE}"
  psql -X -v ON_ERROR_STOP=1 -d postgres -v db="$PGDATABASE" <<'SQL'
DROP DATABASE IF EXISTS :"db" WITH (FORCE);
CREATE DATABASE :"db" OWNER murimios;
SQL
  pg_restore --exit-on-error --jobs="${RESTORE_JOBS:-2}" --dbname="$PGDATABASE" "$WORK/archive/database.dump"
  # Database-level privileges are not part of a per-database dump.
  psql -X -v ON_ERROR_STOP=1 -c "GRANT CONNECT ON DATABASE \"${PGDATABASE}\" TO murimios_app"
  local restored=$SECONDS

  log "restoring Data Protection key ring"
  find "$KEY_DIR" -mindepth 1 -delete
  tar -C "$KEY_DIR" -xzf "$WORK/archive/keys.tar.gz"
  chown -R 1654:1654 "$KEY_DIR" 2>/dev/null || true
  log "restore complete: $wanted, migration $(latest_migration); download+decrypt $((fetched - start))s, database $((restored - fetched))s, total $((SECONDS - start))s"
}

case "${1:-backup}" in
  backup) do_backup ;;
  list) do_list ;;
  restore) shift; do_restore "$@" ;;
  *) die "unknown command $1" ;;
esac
