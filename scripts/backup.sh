#!/usr/bin/env bash
# Back up the CELD database to a compressed custom-format dump (pg_dump -Fc).
#   scripts/backup.sh [compose-file]        default compose file: docker-compose.prod.yml
# Writes backups/celd-<UTC timestamp>.dump (git-ignored) and prints its path on the last line.
# For a hosted database, run pg_dump directly instead: see docs/recovery.md.
set -euo pipefail
cd "$(dirname "$0")/.."
COMPOSE_FILE="${1:-docker-compose.prod.yml}"
mkdir -p backups
OUT="backups/celd-$(date -u +%Y%m%dT%H%M%SZ).dump"

docker compose -f "$COMPOSE_FILE" exec -T db pg_dump -U celd -d celd -Fc --no-owner > "$OUT"
# A dump that pg_restore cannot list is not a backup.
docker compose -f "$COMPOSE_FILE" exec -T db pg_restore --list < "$OUT" > /dev/null
echo "Backup written and readable: $OUT ($(wc -c < "$OUT") bytes)" >&2
echo "$OUT"
