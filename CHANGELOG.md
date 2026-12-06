# Changelog — CELD Group 2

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
