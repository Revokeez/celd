# Requirements traceability matrix (AC-12)

**Baseline:** CELD SRS v1.1.1 · **Tested revision:** `10637ab0efacf60dfc6fa91692ce9d22e34f2147` · **Updated:** 2026-12-06

Every row links a requirement to the code that implements it, the check that verifies it, and the **executed** result at the tested revision. "Pass" means the check ran at `10637ab` and passed. A check that has not run is marked **Not run**, never Pass.

**Evidence files at `10637ab`:**

| File | What it is | Result |
| --- | --- | --- |
| [evidence/tests-10637ab.trx](evidence/tests-10637ab.trx) | Full suite: 53 unit + 42 integration (PostgreSQL 16, Testcontainers) | **95 / 95 passed** |
| [evidence/release-10637ab.md](evidence/release-10637ab.md) | Release image on the production-like stack: lifecycle, SHA, restart, performance, backup/restore | **All sections passed** |
| [ci-quality-gates.md](ci-quality-gates.md) | Deliberate defect: green → red → green | 95 → 4 failed → 95 |
| [evidence/baseline-768fd80.trx](evidence/baseline-768fd80.trx) | Suite before this change, at `origin/main` `768fd80` | 79 / 79 passed |

Environment for all of the above: Windows 11 Enterprise 10.0.26200, .NET SDK 10.0.402, Node 24.14.0, Docker 29.9.2, PostgreSQL 16 (alpine).

## 1. Acceptance criteria

| AC | Requirements | Implementation | Verification | Result @ `10637ab` |
| --- | --- | --- | --- | --- |
| AC-01 | FR-CAT-001, FR-CAT-002 | `EquipmentService.ListAsync`, `GetAsync` | IT `Visitor_lists_seeded_catalog_with_availability`, `Catalog_search_and_category_filter_including_empty_result`, `Missing_item_is_a_controlled_not_found`. Unit: catalog search tests. Release §3 step 4 | **Pass** |
| AC-02 | FR-AUT-001, FR-AUT-002, NFR-SEC-001 | `AuthService`, `SessionCookieEvents`, cookie options in `Program.cs` | IT `Valid_accounts_sign_in_and_see_their_role` (×2), `Wrong_password_and_unknown_user_get_identical_responses`, `Ended_session_cannot_be_replayed`, `Session_cookie_is_HttpOnly_Secure_and_SameSite_Strict`. Release §3 steps 6-10 (step 8 cookie: `secure; samesite=strict; httponly`) | **Pass** |
| AC-03 | FR-RES-001, DR-006 | `ReservationService.CreateAsync` | IT `Reserved_item_becomes_unavailable_to_another_student`. Unit `Reserve_available_item…`, `Reserve_unavailable_item…`. Release §3 steps 11-12 | **Pass** |
| AC-04 | BR-RES-002, NFR-REL-001 | Filtered unique index `IX_Reservations_OneActivePerItem` (`CeldDbContext`, migration `InitialCreate`) | IT `Parallel_reserve_requests_yield_exactly_one_active_reservation` (20 parallel), `Database_index_rejects_a_competitor_that_slipped_past_the_availability_check` (forced race), `Database_refuses_a_second_active_reservation_inserted_directly` | **Pass** |
| AC-05 | BR-AUT-001, BR-AUT-002 | `CurrentUser`, `ReservationService.CanView` | IT `Student_cannot_read_or_cancel_another_students_reservation`, `Reservation_owner_comes_from_the_session_not_the_request_body`. Unit ownership tests. Release §3 step 13 (404) | **Pass** |
| AC-06 | FR-RES-003 | `ReservationTransitions` (Cancel), `ReservationService.TransitionAsync` | IT `Owner_cancels_and_record_stays_in_history_and_item_is_available`. Unit `Owner_cancels_Reserved…`. Release §4 step 7 | **Pass** |
| AC-07 | BR-AUT-003, FR-STF-001 | `[Authorize(Roles="Staff")]` + `CentralApplicationService.Require` | IT `Students_and_visitors_cannot_record_pickup_or_return_or_see_the_staff_queue`, `Staff_queue_pickup_return_and_item_can_be_reserved_again`. Release §3 step 14 (403) | **Pass** |
| AC-08 | FR-STF-002 | Transitions RecordPickup/RecordReturn | IT `Staff_queue_pickup_return_and_item_can_be_reserved_again`. Unit `Staff_records_pickup_then_return…`. Release §3 steps 16-19 | **Pass** |
| AC-09 | BR-RES-003, stale updates | `ReservationTransitions.Legal`, `Reservation.Version` token | IT `Invalid_and_repeated_transitions_are_conflicts_with_no_extra_history`, `Stale_pickup_is_rejected_when_the_reservation_changed_underneath_it`, `Parallel_cancel_and_pickup_accept_exactly_one`. Unit: all 24 cases of `Only_the_three_SRS_transitions_are_allowed`. Deliberate-defect demo (4 of these failed as expected) | **Pass** |
| AC-10 | BR-RES-004, NFR-REL-002, DR-005 | One `SaveChanges` per change + `HistoryOperations` | IT `Full_lifecycle_records_one_event_per_change_with_actor_and_time`, `Failed_history_write_rolls_back_the_new_reservation`, `Failed_history_write_rolls_back_the_status_change` (trigger-forced), `Records_survive_an_application_restart`. Release §3 step 18, §4 step 6 | **Pass** |
| AC-11 | NFR-USAB-001 | `client/src` | Manual procedure, [acceptance-procedure.md](acceptance-procedure.md) part B. Screenshots in `evidence/ui-improvements/` show the states but are **not** the witnessed procedure | **Not run** (witnessed procedure pending) |
| AC-12 | NFR-TEST-001 | This file, TRX files named by SHA | This matrix: every row names its check and the revision it ran at | **Met** at `10637ab` |
| AC-13 | Reproducible setup | README, lock files, `.env.example`, `scripts/clean-checkout.sh` | `scripts/clean-checkout.sh`: fresh clone → README steps → tests → client build → start → smoke. The CI jobs also run from a fresh checkout | **Not run** by the script yet (see §3). CI clean-checkout runs once pushed |
| AC-14 | NFR-CI-001 | `.github/workflows/ci.yml` (3 jobs) | [ci-quality-gates.md](ci-quality-gates.md): deliberate defect `e258f04` → 4 failures. Revert `24cb3f9` → green | **Pass locally.** CI run URLs to be added after push |
| AC-15 | Deployment | `Dockerfile`, `docker-compose.prod.yml`, `/api/version`, `/healthz`, [deployment.md](deployment.md) | `scripts/verify-release.sh` → [release-10637ab.md](evidence/release-10637ab.md): image built from `10637ab`, `/api/version` = `10637ab0…`, Production config (masked), lifecycle, restart continuity, persistence | **Pass on the production-like stack.** Hosted Render run **Not run** (deployment.md §4) |
| AC-16 | NFR-PERF-001 | Indexed queries, `Seed:PerformanceData` | `scripts/perf.mjs` on the release container with 50 items and 102 historical reservations: slowest 5.1 ms across 3 URLs × 10 runs (limit 2000 ms). IT `Catalog_and_staff_queue_respond_within_two_seconds_on_the_performance_dataset` (CI gate) | **Pass** |

## 2. Production hardening (Day 6 feedback) and Day 7 risks

| ID | Requirement / risk | Implementation | Verification (observable result) | Result @ `10637ab` |
| --- | --- | --- | --- | --- |
| OPS-1 | Session continuity across restarts (NFR-REL-002, FR-AUT-002) | Data Protection keys in PostgreSQL (ADR-004) | IT-OPS-01 `Signed_in_session_survives_an_application_restart`. **Negative control** IT-OPS-02 `Without_persisted_keys_a_restart_signs_everyone_out` (401). Release §4: `docker compose restart app`, then the old cookie gets 200 | **Pass** |
| OPS-2 | Schema evolution (R4) | EF Core migrations, `DatabaseMigrator` baseline | IT-OPS-03 `Schema_is_built_by_migrations_and_matches_the_model`. IT-OPS-04 `Legacy_database_without_migration_history_is_baselined_and_upgraded`. Release §1 log: "Applying 2 migration(s)" | **Pass** |
| OPS-3 | Backup and restore (R4) | `scripts/backup.sh`, `scripts/restore.sh`, [recovery.md](recovery.md) | Release §6: 102/271/1 rows before backup, 0 after simulated loss, 102/271/1 after restore | **Pass** |
| OPS-4 | Authentication abuse, excessive requests (R3) | `Http/Operations.cs` `RateLimits`, `[EnableRateLimiting]` on login | IT-OPS-05 `Repeated_sign_in_attempts_are_throttled` (429). IT-OPS-06 `Excessive_api_requests_are_throttled_but_health_check_is_not` | **Pass** |
| OPS-5 | Release identity and health (AC-15) | `/api/version`, `/healthz`, `GIT_SHA` build argument | IT-OPS-07. Release §1: image label and `/api/version` both equal the commit | **Pass** |
| OPS-6 | No internal details in errors (FR-ERR-001) | Problem details + `/api/{**rest}` 404 | IT-OPS-08. Release §2: problem+json body | **Pass** |
| OPS-7 | Secrets not in the repository | `appsettings.json` has an empty connection string; `.env` git-ignored; `.env.example` | Review: `git grep -n "Password=" -- server` finds nothing at `10637ab`. **Action:** the password removed from `appsettings.json` is still in Git history and must be rotated | **Pass** (file); rotation pending |
| R1 | Equipment monopolization | None. A rule change needs approval | `Finding_R1_one_student_can_hold_every_item_at_once` (7 of 7 held, 0 available to others) | Finding **confirmed**; mitigation awaiting approval |
| R2 | Abandoned reservations, cycling | None. A rule change needs approval | `Finding_R2_reserve_cancel_cycles_are_unlimited_and_reservations_never_expire` | Finding **confirmed**; mitigation awaiting approval |
| R5 | Central service growth | ADR-005 guardrails | `ArchitectureGuardrailTests` AG-01 to AG-05 | **Pass** |

## 3. Still open

| Item | Owner action |
| --- | --- |
| AC-11 witnessed manual procedure | Run acceptance-procedure.md part B with a witness and fill in the Observed column |
| AC-13 scripted clean checkout | Run `scripts/clean-checkout.sh` and commit `docs/evidence/clean-checkout-<sha>.md` |
| AC-14 CI URLs | Push `ci-demo/deliberate-defect` and record the red and green run URLs |
| AC-15 hosted | Deploy to Render, run deployment.md §3, and commit `docs/evidence/hosted-<sha>.md` |
| R1, R2 | Stakeholder decision (day7-risk-register.md §3) |
| Password rotation | Rotate the PostgreSQL password that was committed in `appsettings.json` |
