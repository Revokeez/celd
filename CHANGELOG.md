# Changelog — CELD Group 2

## Browser security headers — 2026-12-06

**Commits:** `54d8174`, `dd24556` (tested revision), then documentation and evidence. **Why:** the MDN HTTP Observatory scan of the deployed site (CSP, HSTS, X-Content-Type-Options, X-Frame-Options and Referrer-Policy missing).
**Tests:** 120 / 120 pass at `dd24556` (68 unit + 52 integration, `docs/evidence/tests-dd24556.trx`). Release verification passed (`docs/evidence/release-dd24556.md`).
No business behaviour changed. Details: `docs/security-headers.md`.

### Added

- Every response, including errors, sends: `Content-Security-Policy` (only this origin; `default-src 'none'`, `frame-ancestors 'none'`), `Strict-Transport-Security: max-age=63072000; includeSubDomains` (outside Development), `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Cross-Origin-Opener-Policy: same-origin`, `Cross-Origin-Embedder-Policy: require-corp`, `Cross-Origin-Resource-Policy: same-origin`, `Permissions-Policy` (unused features off) and `X-Permitted-Cross-Domain-Policies: none`.
- `Cache-Control: no-store` on `/api/*` and `/healthz`. The `Server: Kestrel` header is no longer sent.
- CSRF cookie options stated explicitly: `HttpOnly`, `SameSite=Strict`, `Secure` on HTTPS requests.
- Tests IT-SEC-01 to IT-SEC-06. Smoke test steps 26-28 check the headers on a deployed app, so the hosted check (deployment.md §3) covers them too.

### Fixed

- HSTS was never sent behind Render's proxy. `UseHsts()` only adds it to requests the app sees as HTTPS, and the proxy forwards plain HTTP. The header is now sent on every response outside Development (browsers ignore it over plain HTTP).
- Caught before release: forcing the CSRF cookie to `Secure` (`SecurePolicy = Always`) makes ASP.NET throw on plain-HTTP requests, which broke sign-in on the production-like stack (500). Fixed in `dd24556`; IT-SEC-06 guards it.

### Merged from the team

- `02abeed` (Edwin Vazquez Vega): README section on applying migrations manually; `appsettings.json` seeds nothing by default and has no connection-string entry.
- `23da48e` (merge): `appsettings.Development.json` turns seeding on for `dotnet run`, so the README setup still creates the demo data. Verified: `docs/evidence/clean-checkout-23da48e.md` (120 tests, 28 smoke checks) and `docs/evidence/release-23da48e.md` (all sections passed).

### Still to do

- Deploy, then rescan with the Observatory. The scan that prompted this was of the old deployment.

## Release verification, clean checkout and dependency fixes — 2026-12-06

**Commits:** `9913e3e`, `abfe4c7`, `d6cb908` (tested revision), then documentation and evidence.
**Tests:** 114 / 114 pass at `d6cb908` (68 unit + 46 integration on PostgreSQL 16, `docs/evidence/tests-d6cb908.trx`).
No business behaviour changed.

### Fixed

- **`scripts/clean-checkout.sh` could delete the developer's database.** The clone is also named `celd`, so its `docker compose down -v` targeted the developer's `celd_celd-data` volume. The script now uses its own Compose project (`celd-clean-<sha>-<pid>`) and port (`DB_PORT`, default 55432), and frees port 5080 on exit. `docker-compose.yml` reads `DB_PORT` (default 5432, so nothing changes for normal use).
- **Dependencies with known vulnerabilities.** Upgraded EF Core Design, DataProtection.EntityFrameworkCore, EF Core Sqlite and Mvc.Testing to 10.0.15, Npgsql EF Core to 10.0.4, Testcontainers.PostgreSql to 4.17.0, and Vite to 7.3.8 (exact version). `dotnet list package --vulnerable --include-transitive` and `npm audit` now report none. Lock files were regenerated.
- The clean-checkout report no longer contains local paths (user name), because it is committed to a public repository.

### Evidence (all at `d6cb908`)

| File | Result |
| --- | --- |
| `docs/evidence/tests-d6cb908.trx` | 114 / 114 passed |
| `docs/evidence/release-d6cb908.md` | Release image: SHA match, lifecycle with the v1.2 rules, session survives restart, performance (slowest 5.6 ms on 50 items / 103 historical reservations), backup/restore drill (103 / 273 / 1 rows) |
| `docs/evidence/clean-checkout-d6cb908.md` | AC-13: fresh clone, README steps only, 114 tests, client build, 25 smoke checks. **Reproducible: yes** |

### Documentation

- `docs/rtm.md`: every result now cites `d6cb908`. AC-13 is Pass. New row OPS-8 (no known-vulnerable dependencies).
- README status, `deployment.md` §4, `recovery.md` drill counts, risk register R4 evidence, and the acceptance procedure's performance note point to the `d6cb908` evidence.
- Open items (rtm.md §3): AC-11 witnessed run, AC-14 GitHub run URLs, AC-15 hosted Render run, the approver name, and rotating the database password.

## SRS v1.2 reservation rules — 2026-12-06

**Commit:** `d22442b` · **Why:** Day 7 risks R1 and R2, approved by the stakeholder on 2026-12-06.
**Tests:** 114 / 114 pass at `d22442b` (`docs/evidence/tests-d22442b.trx`).

### Added

| Rule | Behaviour | Error when refused |
| --- | --- | --- |
| BR-RES-009 (R1) | A student may hold at most **2** active reservations (Reserved + Checked out) | 409 `reservation_limit_reached` |
| BR-RES-010 (R2) | A reservation not picked up within **48 hours** becomes **Expired**, and the item is free again | — (automatic, recorded in history by "System") |
| BR-RES-011 (R2) | After cancelling, the same student waits **10 minutes** before reserving that item again | 409 `cooldown_active` |

- The values are settings in the `Reservations` configuration section: `MaxActivePerStudent`, `PickupWindowHours`, `CancelCooldownMinutes`, `ExpirySweepSeconds`.
- **The cap holds under concurrency.** The student's row is locked inside the reservation transaction. Without the lock, 7 parallel requests all succeeded. With it, exactly 2 succeed.
- **Expiry** is done by a background job that runs every 5 minutes and also at startup.
- New migration `SystemActorForExpiry`: a history event may have no human actor.
- **Client:**
  - "Expired" status badge and staff filter.
  - "Pick up by" deadline on reservations.
  - History shows "System" for automatic changes.
- **Tests:**
  - `ReservationPolicyTests` (unit).
  - `ReservationRulesTests` (PostgreSQL), including a parallel race for the cap and the job running end to end.
  - These replace `Day7FindingsTests`.
- The smoke test checks the cap and the cooldown on every release verification.

### Documentation

- `docs/day7-risk-register.md`: approval recorded with the SRS v1.2 rule text; R1 and R2 marked implemented, with their verification.
- `docs/rtm.md`: new rows BR-RES-009 to BR-RES-011; results at `d22442b` (114 / 114).
- `README.md`: v1.2 rules, the `Reservations` settings, new 409 codes and the Expired filter.
- ADR-005: where the new rules went, and that the central service did not grow.
- `docs/deployment.md`: the reservation settings.
- `docs/recovery.md`: warning about rolling back to a release older than `d22442b`.

## Day 7 hardening — 2026-12-06

**Branch:** `day7-hardening`, based on `origin/main` at `768fd80`
**Commits:** `799a408`, `10637ab` (tested revision), `0bc38ca` (documentation and evidence)
**Why:** this release responds to the Day 6 evaluation feedback and the Day 7 production risks.
**Tests:** 95 / 95 pass at `10637ab` (53 unit + 42 integration on PostgreSQL 16). The baseline before these changes was 79 / 79.

### Added

- **EF Core migrations** replace `EnsureCreatedAsync()`. There are two migrations: `InitialCreate` and `AddDataProtectionKeys`.
  - A database created by `EnsureCreated`, such as the current Render database, is upgraded automatically at startup.
  - Existing data is kept during that upgrade.
- **Sessions survive restarts and redeploys.** The keys that encrypt the session and CSRF cookies are now stored in PostgreSQL, in the `DataProtectionKeys` table.
- **Rate limiting** per client IP. Clients over the limit get **429** with `errorCode: rate_limited`.
  - Sign-in: 10 attempts per minute.
  - Other API calls: 300 per minute.
- **`GET /healthz`** returns `Healthy` when the database is reachable.
- **`GET /api/version`** reports the running commit SHA and environment.
- **Reverse-proxy support.** Set `ForwardedHeaders__Enabled=true` on Render so the app sees the real client IP.
- **Unknown `/api/...` paths** now return a problem+json 404 instead of the client's HTML page.
- **Production-like stack:** `docker-compose.prod.yml` and `.env.example`.
- **Scripts:**

  | Script                                    | Purpose                                                                            |
  | ----------------------------------------- | ---------------------------------------------------------------------------------- |
  | `scripts/verify-release.sh`               | Full release check: exact SHA, lifecycle, restart, performance, backup and restore |
  | `scripts/smoke.mjs`                       | Post-deploy checks against any URL                                                 |
  | `scripts/perf.mjs`                        | NFR-PERF-001 timings                                                               |
  | `scripts/backup.sh`, `scripts/restore.sh` | Database backup and restore                                                        |
  | `scripts/clean-checkout.sh`               | AC-13 reproducibility from a fresh clone                                           |

- **CI `release` job:** builds the Docker image and runs `verify-release.sh` on every push.
- **New tests:**

  | Test file                    | What it covers                                                                                                                      |
  | ---------------------------- | ----------------------------------------------------------------------------------------------------------------------------------- |
  | `ProductionReadinessTests`   | Restart continuity (and a control test without stored keys), migrations, legacy upgrade, rate limits, health and version, 404 shape |
  | `PerformanceTests`           | 50 items and 100 past reservations, every request under 2 s                                                                         |
  | `Day7FindingsTests`          | Showed that risks R1 and R2 existed (replaced in `d22442b` by the rule tests)                                                       |
  | `ArchitectureGuardrailTests` | Keeps `CentralApplicationService` thin (ADR-005)                                                                                    |

### Changed

- **`Dockerfile`:**
  - Restores packages in locked mode, so it uses the exact versions CI tested.
  - Bakes the commit SHA into the image (`GIT_SHA` build argument).
  - Runs as a non-root user.
- **`Program.cs`:**
  - Applies migrations at startup.
  - Chooses where Data Protection keys are stored when they are first needed, so every configuration source applies.
  - Serves the static client files before authentication.
- **README:** updated for the Day 7 status, setup with environment variables, the new scripts, and the new endpoints.

### Security

- Removed a plaintext database password from `appsettings.json`. **It is still in Git history and must be rotated.**

### Documentation

| Document                     | Content                                                                       |
| ---------------------------- | ----------------------------------------------------------------------------- |
| `docs/rtm.md`                | Traceability matrix: requirement → code → test → result at `10637ab`          |
| `docs/day7-risk-register.md` | Risks R1–R5, prioritized. R1 and R2 mitigations approved and implemented in `d22442b` |
| `docs/adr/ADR-004-…`         | Migrations, key storage, recovery                                             |
| `docs/adr/ADR-005-…`         | Profile B disadvantages and guardrails for the central service                |
| `docs/deployment.md`         | Render settings and how to verify a hosted release                            |
| `docs/recovery.md`           | Backup, restore, rollback                                                     |
| `docs/ci-quality-gates.md`   | Deliberate-defect demonstration: commit `e258f04` → revert `24cb3f9`          |
| `docs/evidence/`             | `tests-10637ab.trx`, `release-10637ab.md`, `baseline-768fd80.trx`             |
