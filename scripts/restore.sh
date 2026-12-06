#!/usr/bin/env bash
# Restore the CELD database from a dump made by scripts/backup.sh. DESTRUCTIVE: replaces the current data.
#   scripts/restore.sh <dump-file> [compose-file]     default compose file: docker-compose.prod.yml
# Steps: stop the app (no writes during restore), drop and recreate the database, pg_restore, start the app.
# On start the app runs any newer migrations, so a dump from an older release is upgraded in place.
set -euo pipefail
cd "$(dirname "$0")/.."
DUMP="${1:?Usage: scripts/restore.sh <dump-file> [compose-file]}"
COMPOSE_FILE="${2:-docker-compose.prod.yml}"
[ -s "$DUMP" ] || { echo "Dump file $DUMP is missing or empty" >&2; exit 1; }

docker compose -f "$COMPOSE_FILE" stop app
docker compose -f "$COMPOSE_FILE" exec -T db psql -U celd -d postgres -v ON_ERROR_STOP=1 \
  -c 'DROP DATABASE IF EXISTS celd WITH (FORCE);' -c 'CREATE DATABASE celd OWNER celd;'
docker compose -f "$COMPOSE_FILE" exec -T db pg_restore -U celd -d celd --no-owner --exit-on-error < "$DUMP"
docker compose -f "$COMPOSE_FILE" start app
echo "Restored $DUMP" >&2
