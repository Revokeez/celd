#!/usr/bin/env bash
# AC-13 reproducible setup: clone the committed repository into an empty folder and follow ONLY the
# README steps: prerequisites, database, configuration, restore/build, tests, client build, start, use.
# Writes docs/evidence/clean-checkout-<short-sha>.md in THIS repository.
#
#   scripts/clean-checkout.sh [repo-url-or-path]     default: this repository (committed state only)
#
# Nothing from this working copy leaks in: no bin/obj, node_modules, .env or uncommitted files.
# Configuration uses environment variables (README section 3, option B). They take precedence over any
# user-secrets this machine may hold, so the run cannot borrow a developer's local settings.
set -euo pipefail
HERE="$(cd "$(dirname "$0")/.." && pwd)"
SOURCE="${1:-$HERE}"
SHA="$(git -C "$HERE" rev-parse HEAD)"
SHORT="$(git -C "$HERE" rev-parse --short HEAD)"
WORK="$(mktemp -d)"
# Own Compose project and port: the clone is also named "celd", and without this its `down -v` would
# delete the developer's local database volume (celd_celd-data).
export COMPOSE_PROJECT_NAME="celd-clean-$SHORT-$$"
export DB_PORT="${DB_PORT:-55432}"
REPORT="$HERE/docs/evidence/clean-checkout-$SHORT.md"
API_LOG="$WORK/api.log"
step() { printf '\n### %s\n\n```text\n' "$1" >> "$REPORT"; }
endstep() { printf '```\n' >> "$REPORT"; }
run() { echo "\$ $*" >> "$REPORT"; "$@" 2>&1 | { grep -v -E 'NU1900|^\s*$' || true; } | tail -"${TAIL:-6}" >> "$REPORT"; }

cleanup() {
  [ -n "${API_PID:-}" ] && kill "$API_PID" 2>/dev/null || true
  # `dotnet run` starts the app as a child process; make sure nothing is left listening on 5080.
  if command -v taskkill >/dev/null 2>&1; then
    for pid in $(netstat -ano 2>/dev/null | awk '/:5080 .*LISTENING/ {print $NF}' | sort -u); do taskkill //PID "$pid" //F >/dev/null 2>&1 || true; done
  elif command -v fuser >/dev/null 2>&1; then
    fuser -k 5080/tcp >/dev/null 2>&1 || true
  fi
  (cd "$WORK/celd" 2>/dev/null && docker compose down -v >/dev/null 2>&1) || true
}
trap cleanup EXIT

{
  echo "# Clean-checkout reproducibility run — \`$SHORT\`"
  echo
  echo "| Field | Value |"
  echo "| --- | --- |"
  echo "| Commit | \`$SHA\` |"
  echo "| Date (UTC) | $(date -u +%Y-%m-%dT%H:%M:%SZ) |"
  echo "| Machine | $(uname -s) $(uname -r) |"
  echo "| Empty folder | new temporary directory (mktemp -d) |"
  echo "| Script | \`scripts/clean-checkout.sh\` (follows README sections 1-6) |"
} > "$REPORT"

step "1. Clone into an empty folder and check out the commit"
run git clone --quiet --no-local "$SOURCE" "$WORK/celd"
cd "$WORK/celd"
run git checkout --quiet "$SHA"
run git log -1 --format='%H %s'
run ls -A
endstep

step "2. Prerequisites (README section 1)"
run dotnet --version
run node --version
run docker version --format 'Docker {{.Server.Version}}'
endstep

step "3. Configure (README sections 2-3) and start the database"
cp .env.example .env
for k in POSTGRES_PASSWORD SEED_STUDENT1_PASSWORD SEED_STUDENT2_PASSWORD SEED_STAFF1_PASSWORD; do
  sed -i "s/^$k=.*/$k=$(openssl rand -hex 12)/" .env
done
set -a; . ./.env; set +a
echo "\$ cp .env.example .env   (values replaced with random ones; not shown)" >> "$REPORT"
run docker compose up -d --wait
echo "(Compose project $COMPOSE_PROJECT_NAME, database on port $DB_PORT)" >> "$REPORT"
export ConnectionStrings__Celd="Host=localhost;Port=$DB_PORT;Database=celd;Username=celd;Password=$POSTGRES_PASSWORD"
export Seed__Users__0__Password="$SEED_STUDENT1_PASSWORD" Seed__Users__1__Password="$SEED_STUDENT2_PASSWORD" Seed__Users__2__Password="$SEED_STAFF1_PASSWORD"
endstep

step "4. Restore with lock files and build (README section 4)"
run dotnet restore tests/Celd.Tests --locked-mode
TAIL=3 run dotnet build tests/Celd.Tests --no-restore -c Release
endstep

step "5. Full test suite: unit + integration on real PostgreSQL (README section 6)"
TAIL=3 run dotnet test tests/Celd.Tests --no-build -c Release
endstep

step "6. Client: locked install, type check, production build (README section 4)"
TAIL=2 run npm --prefix client ci
TAIL=4 run npm --prefix client run build
endstep

step "7. Start the API from the clean checkout and use it"
export Build__Commit="$SHA"   # what the Dockerfile does with GIT_SHA
(cd server/Celd.Api && dotnet run > "$API_LOG" 2>&1) &
API_PID=$!
for _ in $(seq 120); do [ "$(curl -s -o /dev/null -w '%{http_code}' http://localhost:5080/healthz)" = 200 ] && break; sleep 1; done
grep -E 'Applying|Seeded|Now listening' "$API_LOG" | sed -E 's/\x1b\[[0-9;]*m//g' >> "$REPORT" || true
endstep
printf '\n' >> "$REPORT"
node scripts/smoke.mjs lifecycle --url http://localhost:5080 --expect-sha "$SHA" --expect-env Development --state "$WORK/state.json" \
  | sed 's/^## /### 8. /' >> "$REPORT"

# The report is committed to a public repository: replace local paths (they contain the user name).
node -e '
  const fs = require("fs");
  const [file, ...paths] = process.argv.slice(1);
  let s = fs.readFileSync(file, "utf8");
  for (const p of paths.filter(Boolean)) s = s.split(p).join("<clean-clone>");
  s = s.replace(/[A-Za-z]:\\Users\\[^\\\s]+/g, "<home>").replace(/\/(home|Users)\/[^\/\s]+/g, "<home>");
  fs.writeFileSync(file, s);
' "$REPORT" "$(cygpath -w "$WORK" 2>/dev/null || true)" "$WORK"

printf '\n## Result\n\nEvery step above ran in a fresh clone with no files from the developer working copy. **Reproducible: yes.**\n' >> "$REPORT"
echo "Report: $REPORT"
