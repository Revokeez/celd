# Deployment and release verification (AC-15)

## 1. What gets deployed

One Docker image built from the repository's [Dockerfile](../Dockerfile). It contains the ASP.NET Core API and the built React client in `wwwroot`, on one origin. It is paired with a managed PostgreSQL 16 database. The image:

- restores packages with `--locked-mode` (the versions CI tested),
- records its commit as the `org.opencontainers.image.revision` label and as `Build__Commit`,
- runs as the base image's non-root user, on port 10000.

The exact same image and settings are verified by `scripts/verify-release.sh` (locally and in the CI `release` job), using [docker-compose.prod.yml](../docker-compose.prod.yml).

## 2. Hosted service (Render) configuration

| Setting | Value |
| --- | --- |
| Runtime | Docker, repository root, `Dockerfile` |
| Branch | `main` |
| Auto-Deploy | **After CI Checks Pass**. Only commits where `server`, `client` and `release` all passed are deployed |
| Health check path | `/healthz` (Render waits for 200 before switching traffic) |
| Database | Render PostgreSQL 16. Use its *internal* connection details |

Environment variables (set in the Render dashboard, never in the repo):

| Variable | Value | Why |
| --- | --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` | Secure cookies, HSTS, no developer pages |
| `ConnectionStrings__Celd` | `Host=<internal host>;Port=5432;Database=<db>;Username=<user>;Password=<password>;SSL Mode=Prefer` | Npgsql key=value format, not the `postgres://` URL |
| `ForwardedHeaders__Enabled` | `true` | **Required on Render.** Gives the real client IP to the rate limiter. Without it, every user shares the proxy's address, and 10 sign-ins per minute would be the limit for the whole site. It also lets the app see requests as HTTPS, so the CSRF cookie gets `Secure` ([security-headers.md](security-headers.md) §3) |
| `AllowedHosts` | `<service>.onrender.com` | Rejects requests for other host names |
| `Seed__Enabled` | `true` for the first deploy, then may stay `true` (seeding is idempotent) | Creates the demo accounts and items once. **Required:** seeding is off by default since `02abeed` |
| `Seed__Users__0__Password`, `__1__`, `__2__` | Shared privately with the team | Seed account passwords |
| `DataProtection__KeysPath` | **Remove it if it was set.** | Keys are now stored in PostgreSQL (ADR-004). A path without a persistent disk loses the keys on every restart |
| `Reservations__MaxActivePerStudent`, `Reservations__PickupWindowHours`, `Reservations__CancelCooldownMinutes` | Leave unset to use the approved values (2, 48, 10) | Set only if the stakeholder approves different values (SRS v1.2, BR-RES-009 to BR-RES-011) |

`RENDER_GIT_COMMIT` is injected by Render, and `/api/version` reports it when no `Build__Commit` is baked in. That is how the running SHA is shown.

### First deploy of this release onto the existing database

The existing Render database was created with `EnsureCreated`. At startup the app detects this, baselines `InitialCreate`, and applies `AddDataProtectionKeys` and `SystemActorForExpiry`. The log line reads: *"Database was created without migrations. Baselining it…"*. Existing data is kept (test IT-OPS-04). **Take a backup first** ([recovery.md](recovery.md) §1).

## 3. Verifying a release (run after every deploy)

```bash
export SEED_STUDENT1_PASSWORD=... SEED_STUDENT2_PASSWORD=... SEED_STAFF1_PASSWORD=...
URL=https://<service>.onrender.com
SHA=$(git rev-parse origin/main)

node scripts/smoke.mjs lifecycle --url $URL --expect-sha $SHA --expect-env Production --state hosted.json \
  | tee docs/evidence/hosted-$(git rev-parse --short $SHA).md
# Render dashboard -> Manual Deploy -> "Restart service"; wait for /healthz
node scripts/smoke.mjs after-restart --url $URL --expect-sha $SHA --expect-env Production --state hosted.json \
  | tee -a docs/evidence/hosted-$(git rev-parse --short $SHA).md
```

`lifecycle` checks the health endpoint, that the running commit equals the release SHA, the session cookie's attributes, sign-in, Reserve → Pickup → Return, the history, the negative paths (competing reserve 409, another student's record 404, student pickup 403, missing CSRF token 400), and the browser security headers (CSP, HSTS, X-Frame-Options and the rest, [security-headers.md](security-headers.md)). `after-restart` checks the old session still works with no new sign-in, the reservation made before the restart is still there, and the history is intact.

Note: the smoke test creates two real reservations (one Returned, one Cancelled) in the hosted database. That is acceptable for this demo system, and they stay in history as BR-RES-008 requires.

## 4. Evidence status

| Evidence | Where | Status |
| --- | --- | --- |
| Release image verified end to end on the production-like stack, including the SRS v1.2 rules and security headers | [evidence/release-23da48e.md](evidence/release-23da48e.md) | **Executed** 2026-12-06 at `23da48e` (earlier runs: [release-dd24556.md](evidence/release-dd24556.md), [release-d6cb908.md](evidence/release-d6cb908.md), [release-10637ab.md](evidence/release-10637ab.md)) |
| Fresh clone reproduces build, tests and a running app from the README alone | [evidence/clean-checkout-23da48e.md](evidence/clean-checkout-23da48e.md) | **Executed** 2026-12-06 at `23da48e` (earlier: [clean-checkout-d6cb908.md](evidence/clean-checkout-d6cb908.md)) |
| Same verification in CI on every push | CI job `release` (artifact `release-verification-<sha>`) | Runs once this branch is pushed |
| MDN HTTP Observatory scan of the hosted site after this release | [security-headers.md](security-headers.md) §4 | **Not yet executed.** The earlier scan was of the old deployment, which has none of these headers |
| Hosted Render deployment at the release SHA | `docs/evidence/hosted-<sha>.md` | **Not yet executed.** Needs the Render URL, the deploy and the team's passwords (section 3) |
