#!/bin/sh
# Runs after 10-app-role.sql on the first start of an empty data volume.
# Replaces the development password of murimios_app with POSTGRES_APP_PASSWORD.
set -eu
if [ -z "${POSTGRES_APP_PASSWORD:-}" ]; then
  echo "POSTGRES_APP_PASSWORD is required" >&2
  exit 1
fi
psql -v ON_ERROR_STOP=1 -v app_password="$POSTGRES_APP_PASSWORD" \
  --username "$POSTGRES_USER" --dbname "$POSTGRES_DB" <<'SQL'
ALTER ROLE murimios_app PASSWORD :'app_password';
SQL
