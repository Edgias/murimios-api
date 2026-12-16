#!/bin/bash
# Take one encrypted backup now. The systemd timer installed by droplet/setup.sh runs this.
set -euo pipefail
cd "$(dirname "$0")/.."
COMPOSE="${COMPOSE:-docker compose -f compose.prod.yaml}"
$COMPOSE --profile ops run --rm backup backup
