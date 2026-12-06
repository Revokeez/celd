# Requirements traceability matrix (AC-12)

**Baseline:** CELD SRS v1.2 (v1.1.1 plus the approved rules BR-RES-009 to BR-RES-011, [day7-risk-register.md §3](day7-risk-register.md#3-stakeholder-approval-r1-r2--srs-v12))
**Tested revisions:** `23da48e` (current: merge of the teammate's seed-default change), `dd245562850e13319274e0f021ac2fed62ad7ee4` (security headers) and `d6cb908f5397705cb10e82c7b662b9035e82960d`. **Updated:** 2026-12-06

Every row links a requirement to the code that implements it, the check that verifies it, and the **executed** result. "Pass" means the check ran and passed at `d6cb908` **and** again at `dd24556` (full suite and release run repeated), unless the row names another revision. Row details quote the `d6cb908` run; the `dd24556` run gave the same results (performance: slowest 5.3 ms; backup drill 103 / 273 / 1). A check that has not run is marked **Not run**, never Pass.

**Current evidence:**

| File | What it is | Result |
| --- | --- | --- |
| [evidence/release-23da48e.md](evidence/release-23da48e.md) | Release run at the merge commit `23da48e`: same sections as below, security headers included (steps 26-28) | **All sections passed** |
| [evidence/clean-checkout-23da48e.md](evidence/clean-checkout-23da48e.md) | Fresh clone at `23da48e`, README steps only. Confirms seeding still works in Development now that it is off by default: 120 / 120 tests, 28 smoke checks | **Reproducible: yes** |
| [evidence/tests-dd24556.trx](evidence/tests-dd24556.trx) | Full suite at `dd24556`: the 114 tests below + 6 security-header tests (IT-SEC-01 to IT-SEC-06) | **120 / 120 passed** |
| [evidence/release-dd24556.md](evidence/release-dd24556.md) | Release run at `dd24556`: everything in the `d6cb908` run, plus security headers on the production container (smoke steps 26-28) | **All sections passed** |
| [evidence/tests-d6cb908.trx](evidence/tests-d6cb908.trx) | Full suite at `d6cb908`: 68 unit + 46 integration (PostgreSQL 16, Testcontainers) | **114 / 114 passed** |
| [evidence/release-d6cb908.md](evidence/release-d6cb908.md) | Release run at `d6cb908`: release image on the production-like stack: exact SHA, production config, lifecycle including the v1.2 rules, restart continuity, performance, backup/restore | **All sections passed** |
| [evidence/clean-checkout-d6cb908.md](evidence/clean-checkout-d6cb908.md) | At `d6cb908`: fresh clone, README steps only: locked restore, build, 114 tests, client build, start, smoke | **Reproducible: yes** (25 smoke checks passed) |
| Dependency audit | `dotnet list package --vulnerable --include-transitive` (both projects), `npm audit` (client). No package changed after `d6cb908` | **No known vulnerabilities** |

**Earlier evidence (kept for history):**

| File | Result |
| --- | --- |
| [evidence/tests-d22442b.trx](evidence/tests-d22442b.trx) | 114 / 114 at `d22442b`, the commit that implemented the v1.2 rules |
| [evidence/tests-10637ab.trx](evidence/tests-10637ab.trx), [evidence/release-10637ab.md](evidence/release-10637ab.md) | 95 / 95 and release passed at `10637ab`. The R1/R2 findings were recorded here |
| [ci-quality-gates.md](ci-quality-gates.md) | Deliberate defect at `10637ab` → `e258f04` → `24cb3f9`: 95 → 4 failed → 95 |
| [evidence/baseline-768fd80.trx](evidence/baseline-768fd80.trx) | 79 / 79 before the Day 7 work, at `origin/main` `768fd80` |

Environment: Windows 11 Enterprise 10.0.26200, .NET SDK 10.0.402, Node 24.14.0, Docker 29.9.2, PostgreSQL 16 (alpine).

## 1. Acceptance criteria

| AC | Requirements | Implementation | Verification | Result |
| --- | --- | --- | --- | --- |
| AC-01 | FR-CAT-001, FR-CAT-002 | `EquipmentService.ListAsync`, `GetAsync` | IT `Visitor_lists_seeded_catalog_with_availability`, `Catalog_search_and_category_filter_including_empty_result`, `Missing_item_is_a_controlled_not_found`. Unit: catalog search tests. Release §3 step 4 | **Pass** |
| AC-02 | FR-AUT-001, FR-AUT-002, NFR-SEC-001 | `AuthService`, `SessionCookieEvents`, cookie options in `Program.cs` | IT `Valid_accounts_sign_in_and_see_their_role` (×2), `Wrong_password_and_unknown_user_get_identical_responses`, `Ended_session_cannot_be_replayed`, `Session_cookie_is_HttpOnly_Secure_and_SameSite_Strict`. Release §3 steps 6-10 (step 8 cookie: `secure; samesite=strict; httponly`) | **Pass** |
| AC-03 | FR-RES-001, DR-006 | `ReservationService.CreateAsync` | IT `Reserved_item_becomes_unavailable_to_another_student`. Unit `Reserve_available_item…`, `Reserve_unavailable_item…`. Release §3 steps 11-12 | **Pass** |
| AC-04 | BR-RES-002, NFR-REL-001 | Filtered unique index `IX_Reservations_OneActivePerItem` (`CeldDbContext`, migration `InitialCreate`) | IT `Parallel_reserve_requests_yield_exactly_one_active_reservation` (20 parallel), `Database_index_rejects_a_competitor_that_slipped_past_the_availability_check` (forced race), `Database_refuses_a_second_active_reservation_inserted_directly` | **Pass** |
| AC-05 | BR-AUT-001, BR-AUT-002 | `CurrentUser`, `ReservationService.CanView` | IT `Student_cannot_read_or_cancel_another_students_reservation`, `Reservation_owner_comes_from_the_session_not_the_request_body`. Unit ownership tests. Release §3 step 13 (404) | **Pass** |
| AC-06 | FR-RES-003 | `ReservationTransitions` (Cancel), `ReservationService.TransitionAsync` | IT `Owner_cancels_and_record_stays_in_history_and_item_is_available`. Unit `Owner_cancels_Reserved…`. Release §3 step 24, §4 step 7 | **Pass** |
| AC-07 | BR-AUT-003, FR-STF-001 | `[Authorize(Roles="Staff")]` + `CentralApplicationService.Require` | IT `Students_and_visitors_cannot_record_pickup_or_return_or_see_the_staff_queue`, `Staff_queue_pickup_return_and_item_can_be_reserved_again`. Release §3 step 14 (403) | **Pass** |
| AC-08 | FR-STF-002 | Transitions RecordPickup/RecordReturn | IT `Staff_queue_pickup_return_and_item_can_be_reserved_again`. Unit `Staff_records_pickup_then_return…`. Release §3 steps 16-19 | **Pass** |
| AC-09 | BR-RES-003 (amended in v1.2), stale updates | `ReservationTransitions.Legal` + `CanExpire`, `Reservation.Version` token | IT `Invalid_and_repeated_transitions_are_conflicts_with_no_extra_history`, `Stale_pickup_is_rejected_when_the_reservation_changed_underneath_it`, `Parallel_cancel_and_pickup_accept_exactly_one`. Unit: all 30 cases of `Only_the_three_SRS_transitions_are_allowed` (5 statuses × 3 actions × 2 roles). Deliberate-defect demo (4 of these failed as expected) | **Pass** |
| AC-10 | BR-RES-004, NFR-REL-002, DR-005 | One `SaveChanges` per change + `HistoryOperations` | IT `Full_lifecycle_records_one_event_per_change_with_actor_and_time`, `Failed_history_write_rolls_back_the_new_reservation`, `Failed_history_write_rolls_back_the_status_change` (trigger-forced), `Records_survive_an_application_restart`. Release §3 step 18, §4 step 6 | **Pass** |
| AC-11 | NFR-USAB-001 | `client/src` | Manual procedure, [acceptance-procedure.md](acceptance-procedure.md) part B. Screenshots in `evidence/ui-improvements/` show the states but are **not** the witnessed procedure | **Not run** (needs a human witness) |
| AC-12 | NFR-TEST-001 | This file, evidence files named by SHA | This matrix: every row names its check and the revision it ran at | **Met** |
| AC-13 | Reproducible setup | README, lock files, `.env.example`, `appsettings.Development.json`, `scripts/clean-checkout.sh` | [clean-checkout-23da48e.md](evidence/clean-checkout-23da48e.md) (120 tests, 28 smoke checks) and [clean-checkout-d6cb908.md](evidence/clean-checkout-d6cb908.md): fresh clone in an empty folder, no files from the working copy, README steps only. Locked restore, Release build, 114/114 tests, `npm ci` + type check + build, API start (3 migrations applied, seed), and 25 smoke checks | **Pass** |
| AC-14 | NFR-CI-001 | `.github/workflows/ci.yml` (3 jobs) | [ci-quality-gates.md](ci-quality-gates.md): deliberate defect `e258f04` → 4 failures, revert `24cb3f9` → green | **Pass locally** @ `10637ab`/`e258f04`/`24cb3f9`. GitHub run URLs **Not run**: the demo branch has not been pushed |
| AC-15 | Deployment | `Dockerfile`, `docker-compose.prod.yml`, `/api/version`, `/healthz`, [deployment.md](deployment.md) | [release-d6cb908.md](evidence/release-d6cb908.md): image built from `d6cb908`, image label = `/api/version` = `d6cb908f…`, Production config (masked), lifecycle, restart continuity, persistence | **Pass on the production-like stack.** Hosted Render run **Not run** (deployment.md §4) |
| AC-16 | NFR-PERF-001 | Indexed queries, `Seed:PerformanceData` | Release §5: `scripts/perf.mjs` on the release container with 50 items and 103 historical reservations. Slowest request 5.6 ms across 3 URLs × 10 runs (limit 2000 ms). IT `Catalog_and_staff_queue_respond_within_two_seconds_on_the_performance_dataset` (CI gate) | **Pass** |

## 2. Production hardening (Day 6 feedback), SRS v1.2 rules and Day 7 risks

| ID | Requirement / risk | Implementation | Verification (observable result) | Result |
| --- | --- | --- | --- | --- |
| OPS-1 | Session continuity across restarts (NFR-REL-002, FR-AUT-002) | Data Protection keys in PostgreSQL (ADR-004) | IT-OPS-01 `Signed_in_session_survives_an_application_restart`. **Negative control** IT-OPS-02 `Without_persisted_keys_a_restart_signs_everyone_out` (401). Release §4: `docker compose restart app`, then the old cookie gets 200 with no new sign-in | **Pass** |
| OPS-2 | Schema evolution (R4) | EF Core migrations, `DatabaseMigrator` baseline | IT-OPS-03 `Schema_is_built_by_migrations_and_matches_the_model`. IT-OPS-04 `Legacy_database_without_migration_history_is_baselined_and_upgraded`. Release §1 log: "Applying 3 migration(s)" | **Pass** |
| OPS-3 | Backup and restore (R4) | `scripts/backup.sh`, `scripts/restore.sh`, [recovery.md](recovery.md) | Release §6: 103 reservations / 273 history events / 1 key before backup, 0 after simulated loss, 103/273/1 after restore | **Pass** |
| OPS-4 | Authentication abuse, excessive requests (R3) | `Http/Operations.cs` `RateLimits`, `[EnableRateLimiting]` on login | IT-OPS-05 `Repeated_sign_in_attempts_are_throttled` (429). IT-OPS-06 `Excessive_api_requests_are_throttled_but_health_check_is_not` | **Pass** |
| OPS-5 | Release identity and health (AC-15) | `/api/version`, `/healthz`, `GIT_SHA` build argument | IT-OPS-07. Release §1: image label and `/api/version` both equal the commit | **Pass** |
| OPS-6 | No internal details in errors (FR-ERR-001) | Problem details + `/api/{**rest}` 404 | IT-OPS-08. Release §2: problem+json body | **Pass** |
| OPS-7 | Secrets not in the repository | `appsettings.json` has no connection string (since `02abeed`) and seeds nothing by default; `.env` git-ignored; `.env.example` | `git grep -n "Password=" 23da48e -- server` finds nothing. **Action:** the password removed from `appsettings.json` is still in Git history and must be rotated | **Pass** (files); rotation pending |
| OPS-8 | No dependencies with known vulnerabilities | Patched packages (`d6cb908`): EF Core and DataProtection 10.0.15, Npgsql EF 10.0.4, Testcontainers 4.17.0, Vite 7.3.8 | `dotnet list package --vulnerable --include-transitive` reports none for both projects, and `npm audit` reports 0. The clean-checkout restore shows no NU1901-NU1904 warnings | **Pass** |
| OPS-9 | Browser security headers (MDN HTTP Observatory findings: CSP, HSTS, X-Content-Type-Options, X-Frame-Options, Referrer-Policy, Cross-Origin-*) | `Http/SecurityHeaders.cs` (`54d8174`), CSRF cookie options (`dd24556`), [security-headers.md](security-headers.md) | IT-SEC-01 to IT-SEC-06, with negative controls for the 500 path and plain-HTTP sign-in. Release smoke steps 26-28 on the Production container. Headless Chrome: the client renders under the CSP with no violations | **Pass** @ `dd24556`. Observatory rescan after deploy **Not run** |
| BR-RES-009 | R1: at most 2 active reservations per student (SRS v1.2) | `ReservationPolicy.CheckNewReservationAsync`; student row lock in `ReservationService.CreateAsync` (`d22442b`) | UT-POL-01 to UT-POL-03. IT-POL-01 (5 of 7 items stay available to others). IT-POL-02: 7 parallel requests give exactly 2 created. **Negative control** at `d22442b`: without the lock, 7 of 7 were created (3 of 3 runs). Release §3 steps 22-23: the third reservation is refused with 409 | **Pass** |
| BR-RES-010 | R2: a reservation not picked up within 48 h expires (SRS v1.2) | `ReservationService.ExpireOverdueAsync`, `ReservationExpiryWorker`, `Expired` status, migration `SystemActorForExpiry` (`d22442b`) | UT-POL-07 to UT-POL-09 (expires at 48 h, not at 47 h; checked-out items never expire; Expired is final). IT-POL-04 (Created → Expired by "System"; item free again; staff filter). IT-POL-05 (the job runs on its own). IT-POL-06. Release §3 step 21 (`pickupByUtc` shown) | **Pass** |
| BR-RES-011 | R2: 10-minute cooldown before re-reserving an item you cancelled (SRS v1.2) | `ReservationPolicy` (Cancelled history lookup) (`d22442b`) | UT-POL-04 to UT-POL-06 (blocked, then allowed after 10 min; other students and returns unaffected). IT-POL-03. Release §3 step 25: 409 `cooldown_active` | **Pass** |
| R1 finding | Monopolization existed under v1.1.1 | — | `Finding_R1_…` at `10637ab`: 7 of 7 held, 0 available to others. Replaced by IT-POL-01 | Confirmed @ `10637ab`; **mitigated** since `d22442b` |
| R2 finding | Abandonment and cycling existed under v1.1.1 | — | `Finding_R2_…` at `10637ab`: 20 cycles accepted; a 30-day-old reservation still blocked the item. Replaced by IT-POL-03 and IT-POL-04 | Confirmed @ `10637ab`; **mitigated** since `d22442b` |
| R5 | Central service growth | ADR-005 guardrails | `ArchitectureGuardrailTests` AG-01 to AG-05. The v1.2 rules went into `ReservationPolicy`, and the central service is unchanged | **Pass** |

## 3. Still open

These cannot be completed from the repository or this machine alone.

| Item | Owner action |
| --- | --- |
| AC-11 witnessed manual procedure | Run acceptance-procedure.md part B with a witness and fill in the Observed column |
| AC-14 GitHub run URLs | Push `ci-demo/deliberate-defect` (ci-quality-gates.md §1) and record the red and green run URLs |
| CI on this branch | Open the pull request for `day7-hardening` so the `server`, `client` and `release` jobs run on GitHub |
| AC-15 hosted | Apply the Render settings, deploy, run deployment.md §3, and commit `docs/evidence/hosted-<sha>.md` |
| Approver name | Add the stakeholder's name to the decision table in day7-risk-register.md §3 |
| Observatory rescan | Deploy, rescan the site and record the result in security-headers.md §4 |
| Password rotation | Rotate the PostgreSQL password that was committed in `appsettings.json` |
