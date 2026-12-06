# Requirements traceability matrix (AC-12)

**Baseline:** CELD SRS v1.2 (v1.1.1 plus the approved rules BR-RES-009 to BR-RES-011, [day7-risk-register.md §3](day7-risk-register.md#3-stakeholder-approval-r1-r2--srs-v12))
**Tested revision:** `d22442b` (full test suite). The release-image verification last completed at `10637ab` (§3). **Updated:** 2026-12-06

Every row links a requirement to the code that implements it, the check that verifies it, and the **executed** result. "Pass" means the check ran at the revision named in the result column and passed. A check that has not run is marked **Not run**, never Pass.

**Evidence files:**

| File | What it is | Result |
| --- | --- | --- |
| [evidence/tests-d22442b.trx](evidence/tests-d22442b.trx) | Full suite at `d22442b`: 68 unit + 46 integration, including the SRS v1.2 rule tests | **114 / 114 passed** |
| [evidence/tests-10637ab.trx](evidence/tests-10637ab.trx) | Full suite: 53 unit + 42 integration (PostgreSQL 16, Testcontainers) | **95 / 95 passed** |
| [evidence/release-10637ab.md](evidence/release-10637ab.md) | Release image on the production-like stack: lifecycle, SHA, restart, performance, backup/restore | **All sections passed** |
| [ci-quality-gates.md](ci-quality-gates.md) | Deliberate defect: green → red → green | 95 → 4 failed → 95 |
| [evidence/baseline-768fd80.trx](evidence/baseline-768fd80.trx) | Suite before this change, at `origin/main` `768fd80` | 79 / 79 passed |

Environment for all of the above: Windows 11 Enterprise 10.0.26200, .NET SDK 10.0.402, Node 24.14.0, Docker 29.9.2, PostgreSQL 16 (alpine).

## 1. Acceptance criteria

| AC | Requirements | Implementation | Verification | Result |
| --- | --- | --- | --- | --- |
| AC-01 | FR-CAT-001, FR-CAT-002 | `EquipmentService.ListAsync`, `GetAsync` | IT `Visitor_lists_seeded_catalog_with_availability`, `Catalog_search_and_category_filter_including_empty_result`, `Missing_item_is_a_controlled_not_found`. Unit: catalog search tests. Release §3 step 4 | **Pass** @ `d22442b` |
| AC-02 | FR-AUT-001, FR-AUT-002, NFR-SEC-001 | `AuthService`, `SessionCookieEvents`, cookie options in `Program.cs` | IT `Valid_accounts_sign_in_and_see_their_role` (×2), `Wrong_password_and_unknown_user_get_identical_responses`, `Ended_session_cannot_be_replayed`, `Session_cookie_is_HttpOnly_Secure_and_SameSite_Strict`. Release §3 steps 6-10 (step 8 cookie: `secure; samesite=strict; httponly`) | **Pass** @ `d22442b` |
| AC-03 | FR-RES-001, DR-006 | `ReservationService.CreateAsync` | IT `Reserved_item_becomes_unavailable_to_another_student`. Unit `Reserve_available_item…`, `Reserve_unavailable_item…`. Release §3 steps 11-12 | **Pass** @ `d22442b` |
| AC-04 | BR-RES-002, NFR-REL-001 | Filtered unique index `IX_Reservations_OneActivePerItem` (`CeldDbContext`, migration `InitialCreate`) | IT `Parallel_reserve_requests_yield_exactly_one_active_reservation` (20 parallel), `Database_index_rejects_a_competitor_that_slipped_past_the_availability_check` (forced race), `Database_refuses_a_second_active_reservation_inserted_directly` | **Pass** @ `d22442b` |
| AC-05 | BR-AUT-001, BR-AUT-002 | `CurrentUser`, `ReservationService.CanView` | IT `Student_cannot_read_or_cancel_another_students_reservation`, `Reservation_owner_comes_from_the_session_not_the_request_body`. Unit ownership tests. Release §3 step 13 (404) | **Pass** @ `d22442b` |
| AC-06 | FR-RES-003 | `ReservationTransitions` (Cancel), `ReservationService.TransitionAsync` | IT `Owner_cancels_and_record_stays_in_history_and_item_is_available`. Unit `Owner_cancels_Reserved…`. Release §4 step 7 | **Pass** @ `d22442b` |
| AC-07 | BR-AUT-003, FR-STF-001 | `[Authorize(Roles="Staff")]` + `CentralApplicationService.Require` | IT `Students_and_visitors_cannot_record_pickup_or_return_or_see_the_staff_queue`, `Staff_queue_pickup_return_and_item_can_be_reserved_again`. Release §3 step 14 (403) | **Pass** @ `d22442b` |
| AC-08 | FR-STF-002 | Transitions RecordPickup/RecordReturn | IT `Staff_queue_pickup_return_and_item_can_be_reserved_again`. Unit `Staff_records_pickup_then_return…`. Release §3 steps 16-19 | **Pass** @ `d22442b` |
| AC-09 | BR-RES-003, stale updates | `ReservationTransitions.Legal`, `Reservation.Version` token | IT `Invalid_and_repeated_transitions_are_conflicts_with_no_extra_history`, `Stale_pickup_is_rejected_when_the_reservation_changed_underneath_it`, `Parallel_cancel_and_pickup_accept_exactly_one`. Unit: all 30 cases of `Only_the_three_SRS_transitions_are_allowed` (24 before `Expired` was added). Deliberate-defect demo (4 of these failed as expected) | **Pass** @ `d22442b` |
| AC-10 | BR-RES-004, NFR-REL-002, DR-005 | One `SaveChanges` per change + `HistoryOperations` | IT `Full_lifecycle_records_one_event_per_change_with_actor_and_time`, `Failed_history_write_rolls_back_the_new_reservation`, `Failed_history_write_rolls_back_the_status_change` (trigger-forced), `Records_survive_an_application_restart`. Release §3 step 18, §4 step 6 | **Pass** @ `d22442b` |
| AC-11 | NFR-USAB-001 | `client/src` | Manual procedure, [acceptance-procedure.md](acceptance-procedure.md) part B. Screenshots in `evidence/ui-improvements/` show the states but are **not** the witnessed procedure | **Not run** (witnessed procedure pending) |
| AC-12 | NFR-TEST-001 | This file, TRX files named by SHA | This matrix: every row names its check and the revision it ran at | **Met** at `d22442b` |
| AC-13 | Reproducible setup | README, lock files, `.env.example`, `scripts/clean-checkout.sh` | `scripts/clean-checkout.sh`: fresh clone → README steps → tests → client build → start → smoke. The CI jobs also run from a fresh checkout | **Not run** by the script yet (see §3). CI clean-checkout runs once pushed |
| AC-14 | NFR-CI-001 | `.github/workflows/ci.yml` (3 jobs) | [ci-quality-gates.md](ci-quality-gates.md): deliberate defect `e258f04` → 4 failures. Revert `24cb3f9` → green | **Pass locally.** CI run URLs to be added after push |
| AC-15 | Deployment | `Dockerfile`, `docker-compose.prod.yml`, `/api/version`, `/healthz`, [deployment.md](deployment.md) | `scripts/verify-release.sh` → [release-10637ab.md](evidence/release-10637ab.md): image built from `10637ab`, `/api/version` = `10637ab0…`, Production config (masked), lifecycle, restart continuity, persistence | **Pass on the production-like stack.** Hosted Render run **Not run** (deployment.md §4) |
| AC-16 | NFR-PERF-001 | Indexed queries, `Seed:PerformanceData` | `scripts/perf.mjs` on the release container with 50 items and 102 historical reservations: slowest 5.1 ms across 3 URLs × 10 runs (limit 2000 ms). IT `Catalog_and_staff_queue_respond_within_two_seconds_on_the_performance_dataset` (CI gate) | **Pass** |

## 2. Production hardening (Day 6 feedback) and Day 7 risks

| ID | Requirement / risk | Implementation | Verification (observable result) | Result |
| --- | --- | --- | --- | --- |
| OPS-1 | Session continuity across restarts (NFR-REL-002, FR-AUT-002) | Data Protection keys in PostgreSQL (ADR-004) | IT-OPS-01 `Signed_in_session_survives_an_application_restart`. **Negative control** IT-OPS-02 `Without_persisted_keys_a_restart_signs_everyone_out` (401). Release §4: `docker compose restart app`, then the old cookie gets 200 | **Pass** @ `10637ab`; tests also @ `d22442b` |
| OPS-2 | Schema evolution (R4) | EF Core migrations, `DatabaseMigrator` baseline | IT-OPS-03 `Schema_is_built_by_migrations_and_matches_the_model`. IT-OPS-04 `Legacy_database_without_migration_history_is_baselined_and_upgraded`. Release §1 log: "Applying 2 migration(s)" | **Pass** @ `10637ab`; tests also @ `d22442b` |
| OPS-3 | Backup and restore (R4) | `scripts/backup.sh`, `scripts/restore.sh`, [recovery.md](recovery.md) | Release §6: 102/271/1 rows before backup, 0 after simulated loss, 102/271/1 after restore | **Pass** @ `10637ab`; tests also @ `d22442b` |
| OPS-4 | Authentication abuse, excessive requests (R3) | `Http/Operations.cs` `RateLimits`, `[EnableRateLimiting]` on login | IT-OPS-05 `Repeated_sign_in_attempts_are_throttled` (429). IT-OPS-06 `Excessive_api_requests_are_throttled_but_health_check_is_not` | **Pass** @ `10637ab`; tests also @ `d22442b` |
| OPS-5 | Release identity and health (AC-15) | `/api/version`, `/healthz`, `GIT_SHA` build argument | IT-OPS-07. Release §1: image label and `/api/version` both equal the commit | **Pass** @ `10637ab`; tests also @ `d22442b` |
| OPS-6 | No internal details in errors (FR-ERR-001) | Problem details + `/api/{**rest}` 404 | IT-OPS-08. Release §2: problem+json body | **Pass** @ `10637ab`; tests also @ `d22442b` |
| OPS-7 | Secrets not in the repository | `appsettings.json` has an empty connection string; `.env` git-ignored; `.env.example` | Review: `git grep -n "Password=" -- server` finds nothing at `10637ab`. **Action:** the password removed from `appsettings.json` is still in Git history and must be rotated | **Pass** (file); rotation pending |
| BR-RES-009 | R1: at most 2 active reservations per student (SRS v1.2) | `ReservationPolicy.CheckNewReservationAsync`; student row lock in `ReservationService.CreateAsync` | UT-POL-01 to UT-POL-03. IT-POL-01 (5 of 7 items stay available to others). IT-POL-02: 7 parallel requests give exactly 2 created; **negative control** without the lock gave 7 of 7 (3 of 3 runs). Smoke: third reservation refused with 409 | **Pass** @ `d22442b` |
| BR-RES-010 | R2: a reservation not picked up within 48 h expires (SRS v1.2) | `ReservationService.ExpireOverdueAsync`, `ReservationExpiryWorker`, `Expired` status, migration `SystemActorForExpiry` | UT-POL-07 to UT-POL-09 (expires at 48 h, not at 47 h; checked-out items never expire; Expired is final). IT-POL-04 (Created → Expired by "System"; item free again; staff filter). IT-POL-05 (the job runs on its own). IT-POL-06 | **Pass** @ `d22442b` |
| BR-RES-011 | R2: 10-minute cooldown before re-reserving an item you cancelled (SRS v1.2) | `ReservationPolicy` (Cancelled history lookup) | UT-POL-04 to UT-POL-06 (blocked, then allowed after 10 min; other students and returns unaffected). IT-POL-03 | **Pass** @ `d22442b` |
| R1 finding | Monopolization existed under v1.1.1 | — | `Finding_R1_…` at `10637ab`: 7 of 7 held, 0 available to others. Replaced by IT-POL-01 | Confirmed @ `10637ab`; **mitigated** @ `d22442b` |
| R2 finding | Abandonment and cycling existed under v1.1.1 | — | `Finding_R2_…` at `10637ab`: 20 cycles accepted; a 30-day-old reservation still blocked the item. Replaced by IT-POL-03 and IT-POL-04 | Confirmed @ `10637ab`; **mitigated** @ `d22442b` |
| R5 | Central service growth | ADR-005 guardrails | `ArchitectureGuardrailTests` AG-01 to AG-05. The v1.2 rules went into `ReservationPolicy`; the central service is unchanged | **Pass** @ `d22442b` |

## 3. Still open

| Item | Owner action |
| --- | --- |
| AC-11 witnessed manual procedure | Run acceptance-procedure.md part B with a witness and fill in the Observed column |
| AC-13 scripted clean checkout | Run `scripts/clean-checkout.sh` and commit `docs/evidence/clean-checkout-<sha>.md` |
| AC-14 CI URLs | Push `ci-demo/deliberate-defect` and record the red and green run URLs |
| AC-15 hosted | Deploy to Render, run deployment.md §3, and commit `docs/evidence/hosted-<sha>.md` |
| Release verification at `d22442b` | Rerun `scripts/verify-release.sh` (the local run was interrupted), or take the CI `release` job artifact once the pull request runs. The smoke test now also checks the cap, the cooldown and the pickup deadline |
| Approver name | Add the stakeholder's name to the decision table in day7-risk-register.md §3 |
| Password rotation | Rotate the PostgreSQL password that was committed in `appsettings.json` |
