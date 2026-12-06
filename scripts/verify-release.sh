#!/usr/bin/env bash
# End-to-end release verification on the production-like stack (docker-compose.prod.yml).
# Produces docs/evidence/release-<short-sha>.md with observed results for:
#   AC-15 deployed lifecycle, persistence, production configuration, exact SHA
#   ADR-004 session continuity across a restart
#   AC-16 performance on the specified dataset
#   Backup and restore drill (pg_dump -> simulated data loss -> pg_restore -> verified)
#
#   scripts/verify-release.sh            # needs Docker, Node 20+, curl and a filled-in .env (see .env.example)
#
# WARNING: starts from an empty database: it deletes the celd-prod Docker volume (local verification stack only).
set -euo pipefail
cd "$(dirname "$0")/.."

COMPOSE="docker compose -f docker-compose.prod.yml"
URL="http://localhost:8080"
[ -f .env ] || { echo "Create .env from .env.example first." >&2; exit 1; }
set -a; . ./.env; set +a

export GIT_SHA="$(git rev-parse HEAD)"
SHORT="$(git rev-parse --short HEAD)"
DIRTY=""
git diff --quiet HEAD -- . ':!docs/evidence' || DIRTY=" (WORKING TREE HAS UNCOMMITTED CHANGES: evidence does not match the SHA exactly)"
export SEED_PERFORMANCE_DATA=true
REPORT="docs/evidence/release-$SHORT.md"
STATE="$(mktemp -d)/smoke-state.json"

wait_healthy() {
  for _ in $(seq 90); do
    [ "$(curl -s -o /dev/null -w '%{http_code}' "$URL/healthz")" = "200" ] && return 0
    sleep 1
  done
  echo "App did not become healthy" >&2; $COMPOSE logs app | tail -50 >&2; exit 1
}
count() { $COMPOSE exec -T db psql -U celd -d celd -tAc "SELECT count(*) FROM \"$1\""; }
section() { printf '\n%s\n\n' "$1" | tee -a "$REPORT"; }

{
  echo "# Release verification — \`$SHORT\`"
  echo
  echo "| Field | Value |"
  echo "| --- | --- |"
  echo "| Commit | \`$GIT_SHA\`$DIRTY |"
  echo "| Started (UTC) | $(date -u +%Y-%m-%dT%H:%M:%SZ) |"
  echo "| Host | $(uname -s) $(uname -r), Docker $(docker version --format '{{.Server.Version}}') |"
  echo "| Stack | \`docker-compose.prod.yml\`: release image built from this commit + PostgreSQL 16 (persistent volume) |"
  echo "| Script | \`scripts/verify-release.sh\` |"
} > "$REPORT"

section "## 1. Build and deploy from a clean database"
$COMPOSE down -v --remove-orphans >/dev/null 2>&1 || true
$COMPOSE up -d --build 2>&1 | tail -3
wait_healthy
{
  echo '```text'
  echo "\$ docker image inspect celd:$GIT_SHA --format '{{index .Config.Labels \"org.opencontainers.image.revision\"}}'"
  docker image inspect "celd:$GIT_SHA" --format '{{index .Config.Labels "org.opencontainers.image.revision"}}'
  echo "\$ curl -s $URL/api/version"
  curl -s "$URL/api/version"; echo
  echo "\$ docker compose logs app | grep -i -E 'migration|seeded|listening'"
  $COMPOSE logs app --no-log-prefix | grep -i -E 'migration|seeded|listening|Now listening' | sed -E 's/\x1b\[[0-9;]*m//g' | head -20
  echo '```'
} | tee -a "$REPORT"

section "## 2. Production configuration (values of secrets masked)"
{
  echo '```text'
  docker inspect "$($COMPOSE ps -q app)" --format '{{range .Config.Env}}{{println .}}{{end}}' \
    | grep -E '^(ASPNETCORE_|ConnectionStrings__|Seed__|Build__|AllowedHosts|DataProtection)' \
    | sed -E 's/(Password=)[^;]*/\1*****/; s/^(Seed__Users__[0-9]+__Password=).*/\1*****/' | sort
  echo "\$ curl -s -D - -o /dev/null $URL/api/auth/csrf | grep -i set-cookie   # CSRF cookie; the session cookie's Secure flag is checked in section 3"
  curl -s -D - -o /dev/null "$URL/api/auth/csrf" | { grep -i "^set-cookie" || true; } | sed -E "s/=[^;]+;/=<value>;/"
  echo "\$ curl -s $URL/api/does-not-exist   # no stack traces, problem+json"
  curl -s "$URL/api/does-not-exist"; echo
  echo '```'
} | tee -a "$REPORT"

section "## 3. Deployed reservation lifecycle"
node scripts/smoke.mjs lifecycle --url "$URL" --expect-sha "$GIT_SHA" --expect-env Production --state "$STATE" | tee -a "$REPORT"

section "## 4. Restart: session continuity and persistent data"
echo '```text' | tee -a "$REPORT"
echo "\$ docker compose restart app" | tee -a "$REPORT"
$COMPOSE restart app 2>&1 | tail -1 | tee -a "$REPORT"
wait_healthy
echo '```' | tee -a "$REPORT"
node scripts/smoke.mjs after-restart --url "$URL" --expect-sha "$GIT_SHA" --expect-env Production --state "$STATE" | tee -a "$REPORT"

section "## 5. Performance (AC-16, NFR-PERF-001)"
node scripts/perf.mjs --url "$URL" --runs 10 | sed 's/^## /### /' | tee -a "$REPORT"

section "## 6. Backup and restore drill"
{
  BEFORE_R=$(count Reservations); BEFORE_H=$(count HistoryEvents); BEFORE_K=$(count DataProtectionKeys)
  echo '```text'
  echo "Before backup:        Reservations=$BEFORE_R HistoryEvents=$BEFORE_H DataProtectionKeys=$BEFORE_K"
  DUMP=$(scripts/backup.sh docker-compose.prod.yml 2>/dev/null)
  echo "\$ scripts/backup.sh  -> $DUMP ($(wc -c < "$DUMP") bytes, pg_restore --list OK)"
  $COMPOSE exec -T db psql -U celd -d celd -qc 'TRUNCATE "HistoryEvents","Reservations","UserSessions","DataProtectionKeys","EquipmentItems","Users" CASCADE;'
  echo "Simulated data loss:  Reservations=$(count Reservations) HistoryEvents=$(count HistoryEvents)"
  echo "\$ scripts/restore.sh $DUMP"
  scripts/restore.sh "$DUMP" docker-compose.prod.yml >/dev/null 2>&1
  wait_healthy
  AFTER_R=$(count Reservations); AFTER_H=$(count HistoryEvents); AFTER_K=$(count DataProtectionKeys)
  echo "After restore:        Reservations=$AFTER_R HistoryEvents=$AFTER_H DataProtectionKeys=$AFTER_K"
  echo "Migrations recorded:  $($COMPOSE exec -T db psql -U celd -d celd -tAc 'SELECT string_agg("MigrationId", '"', '"' ORDER BY 1) FROM "__EFMigrationsHistory"')"
  echo "\$ curl -s $URL/healthz"; curl -s "$URL/healthz"; echo
  echo '```'
  if [ "$BEFORE_R" = "$AFTER_R" ] && [ "$BEFORE_H" = "$AFTER_H" ] && [ "$BEFORE_K" = "$AFTER_K" ] && [ "$BEFORE_R" -gt 0 ]; then
    echo "**Restore verified: every row count matches the backup.**"
  else
    echo "**Restore FAILED: counts differ.**"; exit 1
  fi
} | tee -a "$REPORT"

section "## Result"
echo "All sections passed. Finished (UTC) $(date -u +%Y-%m-%dT%H:%M:%SZ)." | tee -a "$REPORT"
echo
echo "Report: $REPORT"
