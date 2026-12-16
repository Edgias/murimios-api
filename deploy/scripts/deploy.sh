#!/bin/bash
# Deploy an image tag on the droplet: pull, back up, migrate, restart with health gating,
# and roll back to the previous tag when the new containers do not become healthy.
#   scripts/deploy.sh <image tag>
# Environment: ENV_FILE (default .env), EXTRA_COMPOSE_ARGS (e.g. "-f compose.local.yaml"),
# SKIP_PULL=1 and SKIP_BACKUP=1 for local rehearsals.
set -euo pipefail
cd "$(dirname "$0")/.."
new_tag="${1:?usage: deploy.sh <image tag>}"
ENV_FILE="${ENV_FILE:-.env}"
COMPOSE="docker compose -f compose.prod.yaml ${EXTRA_COMPOSE_ARGS:-} --env-file $ENV_FILE"
export COMPOSE
[[ "$new_tag" =~ ^[A-Za-z0-9._-]+$ ]] || { echo "invalid tag $new_tag" >&2; exit 2; }
[ -f "$ENV_FILE" ] || { echo "missing $ENV_FILE" >&2; exit 2; }

log() { printf '%s %s\n' "$(date -u +%H:%M:%S)" "$*"; }
current_tag() { sed -n 's/^MURIMIOS_IMAGE_TAG=//p' "$ENV_FILE"; }
set_tag() { sed -i "s/^MURIMIOS_IMAGE_TAG=.*/MURIMIOS_IMAGE_TAG=$1/" "$ENV_FILE"; }

previous_tag="$(current_tag)"
log "deploying $new_tag (current: ${previous_tag:-none})"
set_tag "$new_tag"

abort() { log "ABORT: $1; keeping $previous_tag"; set_tag "$previous_tag"; exit 1; }

if [ "${SKIP_PULL:-0}" != 1 ]; then
  $COMPOSE --profile ops pull api worker migrate backup || abort "image pull failed"
fi

# A fresh backup before any schema change; the stack is still on the previous tag.
if [ "${SKIP_BACKUP:-0}" != 1 ] && $COMPOSE ps --status running --services | grep -qx postgres; then
  log "pre-release backup"
  $COMPOSE --profile ops run --rm backup backup || abort "pre-release backup failed"
fi

log "running migrations"
$COMPOSE run --rm migrate || abort "migrations failed; database left as the migrator left it (see runbook)"

log "starting $new_tag"
if $COMPOSE up -d --wait --wait-timeout "${HEALTH_TIMEOUT:-300}" --remove-orphans; then
  echo "$previous_tag" > .previous-tag
  log "release $new_tag healthy"
  exit 0
fi

log "health gate failed; rolling back to $previous_tag"
$COMPOSE logs --tail 80 api worker || true
set_tag "$previous_tag"
if $COMPOSE up -d --wait --wait-timeout "${HEALTH_TIMEOUT:-300}"; then
  log "rolled back to $previous_tag"
else
  log "ROLLBACK ALSO UNHEALTHY; manual action needed (docs/deployment.md, Rollback)"
fi
exit 1
