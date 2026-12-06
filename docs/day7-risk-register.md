# Day 7 production risk register — Group 2 (Profile B)

**Baseline:** CELD SRS v1.1.1 · **Revision assessed:** `10637ab` · **Date:** 2026-12-06
**Evidence:** [tests-10637ab.trx](evidence/tests-10637ab.trx) (95/95 passed) · [release-10637ab.md](evidence/release-10637ab.md)

**Rule followed:** a mitigation that changes a business requirement (who may reserve what, when, and how often) is **proposed, not implemented**, until the stakeholder approves it (section 3). Mitigations that change no business rule (rate limiting, migrations, backups, guardrails) are implemented and verified.

**Scoring.** Likelihood (L) and Impact (I) are each rated 1-3. Priority = L × I: 7-9 high, 4-6 medium, 1-3 low.

## 1. Summary

| ID | Risk | L | I | Priority | Changes a business rule? | Status |
| --- | --- | --- | --- | --- | --- | --- |
| R1 | Equipment monopolization through excessive reservations | 3 | 3 | **9 High** | Yes | Finding verified. Mitigation **proposed**, awaiting approval |
| R2 | Abandoned reservations and reserve/cancel cycling | 3 | 2 | **6 Medium** | Yes | Finding verified. Mitigation **proposed**, awaiting approval |
| R3 | Authentication abuse and excessive API requests | 2 | 3 | **6 Medium** | No | **Implemented and verified** |
| R4 | Schema evolution, backup restoration, deployment recovery | 2 | 3 | **6 Medium** | No | **Implemented and verified** |
| R5 | Uncontrolled growth of the Central Application Service | 3 | 2 | **6 Medium** | No | **Guardrails implemented and enforced in CI** |

R1 ranks first because it has no technical barrier at all (any student, one click per item), and it makes the desk useless for everyone else.

## 2. Findings

### R1 — Equipment monopolization (priority 9)

**Finding (executed).** `Finding_R1_one_student_can_hold_every_item_at_once` (integration, PostgreSQL): student1 reserved all 7 items; student2 then saw **0 available**. The test log at `10637ab` says: *"student1 holds 7 of 7 items; available to student2: 0"*. The SRS sets no per-student limit, so this is correct behaviour under v1.1.1, and that is exactly the risk.

**Options.**

| Option | Pros | Cons |
| --- | --- | --- |
| A. Cap on active reservations per student (e.g. 2) | Simple, predictable, easy to explain | Needs a number. Rare legitimate multi-item needs are blocked |
| B. One active reservation per student per category | Fair across kinds of equipment | More complex. A kit needing two categories is still allowed, a kit needing two of one is not |
| C. Staff approval for more than N | Flexible | Adds staff workload and a new state to the lifecycle (bigger SRS change) |
| D. Monitoring only (report heavy users to staff) | No rule change | Does not prevent anything |

**Selected (proposed): A, a cap of 2 active (Reserved + CheckedOut) reservations per student.** It is the smallest rule change that removes the risk. It fits the existing model (count active reservations for a student) and does not touch the lifecycle.
**Design if approved:** a `ReservationPolicy` called by `ReservationService.CreateAsync` (not the central service, see ADR-005), returning 409 `reservation_limit_reached`. Under concurrency the cap must hold in the database too: either take a per-student advisory lock in the same transaction, or recount after insert and roll back. An integration test with parallel requests, like AC-04, would prove it.
**Verification plan:** replace the R1 finding test with `Student_cannot_exceed_active_reservation_cap`, plus a parallel-request race test.

### R2 — Abandoned reservations and reserve/cancel cycling (priority 6)

**Finding (executed).** `Finding_R2_reserve_cancel_cycles_are_unlimited_and_reservations_never_expire`: 20 reserve/cancel cycles in a row were all accepted (41 history rows for one item). A reservation backdated 30 days still blocked the item: student2 got 409 `item_unavailable`. Nothing ever releases a reservation that is never picked up.

**Options.**

| Option | Pros | Cons |
| --- | --- | --- |
| A. Expire Reserved after N hours without pickup (new `Expired` status, system actor) | Releases items automatically, keeps history | New status and transition (BR-RES-003 change). Needs a background job |
| B. Staff can cancel a stale reservation by hand | Small change | Relies on staff noticing. New staff transition |
| C. Cooldown: no re-reserving the same item within M minutes of cancelling it | Stops cycling | Annoying after an honest mistake. Does not help with abandonment |
| D. Daily limit on cancellations per student | Stops cycling | Another number to agree |

**Selected (proposed): A with a pickup window of 24 hours, plus C with a 15-minute cooldown on the same item.** A fixes the larger harm (items locked forever). C is cheap and targets cycling. Both need stakeholder numbers and an SRS change, because A adds a lifecycle state.
**Design if approved:** a hosted background service, running every 5 minutes, that moves `Reserved` reservations older than the window to `Expired`. It writes the history event in the same `SaveChanges` call (BR-RES-004) and honours the `Version` token, so a pickup arriving at the same time wins or loses cleanly.
**Interim mitigation with no rule change:** staff can filter the queue to "Reserved" and check the creation dates for stale ones. The queue is sorted newest first, so stale reservations are at the bottom.

### R3 — Authentication abuse and excessive API requests (priority 6) — implemented

**Finding.** Before this change, unlimited password guesses were possible against `/api/auth/login`, and any client could flood the API.
**Mitigation (implemented, `Http/Operations.cs`).** Built-in ASP.NET Core rate limiting, partitioned by client IP:
- Sign-in: **10 attempts per minute** (`RateLimiting:Login`). This limits online guessing. PBKDF2 hashing already makes each guess expensive.
- All `/api` requests: **300 per minute** (`RateLimiting:Api`). Normal browsing is far below this.
- Rejected requests get **429** with the standard problem shape (`category: RateLimited`, `errorCode: rate_limited`). `/healthz` is exempt.
- Behind Render's proxy, `ForwardedHeaders__Enabled=true` makes the limit apply per real client. `ForwardLimit=1` reads only the address the proxy itself added, so a client cannot forge it.

**Why not account lockout:** locking an account after N failures lets anyone lock out a known student (a denial of service against users). Per-IP throttling avoids that. A per-account limit is a possible next step if attacks come from many IPs.
**Why this needs no approval:** no legitimate use is restricted. The limits are settings and can be tuned. The 429 response is a new error category, which is listed in the README API summary.

**Verification (executed):** `Repeated_sign_in_attempts_are_throttled` (3 wrong guesses, then the 4th attempt, even with the right password, gets 429; browsing is unaffected). `Excessive_api_requests_are_throttled_but_health_check_is_not`.
**Residual risk:** attackers spread across many IPs, and a shared campus NAT exhausting the limit for a whole lab (raise `RateLimiting:Login:PermitLimit` if that is seen).

### R4 — Schema evolution, backup restoration, deployment recovery (priority 6) — implemented

**Finding.** `EnsureCreated` could not evolve the deployed schema. Keys were lost on every Render restart. No backup had ever been restored.
**Mitigation (ADR-004):** EF Core migrations with automatic baselining of the existing database, Data Protection keys in PostgreSQL, `backup.sh`/`restore.sh`, a rollback procedure, and expand/contract migrations ([recovery.md](recovery.md)).
**Verification (executed):**
- IT-OPS-03: all migrations are applied and the model matches them.
- IT-OPS-04: a legacy EnsureCreated database is upgraded in place and its existing data survives.
- IT-OPS-01 and IT-OPS-02: the session survives a restart, and the negative control shows the sign-out that happens without stored keys.
- [release-10637ab.md](evidence/release-10637ab.md) §6: backup, simulated loss of all rows, restore, and identical row counts (102 reservations, 271 history events, 1 key).

**Residual risk:** the drill runs against the local production-like stack and in CI. On Render, the managed PostgreSQL's own backups depend on the plan (free databases have none). The `pg_dump` procedure in recovery.md must be run on a schedule by a team member.

### R5 — Uncontrolled growth of the Central Application Service (priority 6) — guardrails implemented

**Finding.** Profile B funnels every use case through one class. Disadvantages D1-D7 are in [ADR-005](adr/ADR-005-central-service-growth-guardrails.md). Without a check, the R1/R2 mitigations would most likely be added to that class.
**Mitigation:** the ADR-005 rules (orchestration only, at most 4 dependencies, at most 15 public methods, controllers only through the central service, no cycles), a defined home for new logic, and a split plan.
**Verification (executed):** `ArchitectureGuardrailTests` AG-01 to AG-05 pass at `10637ab`, and they run in the CI unit tier. Example: adding a `CeldDbContext` parameter to the central service fails AG-01.

## 3. Stakeholder approval request (R1, R2)

Implementation of R1 and R2 is **on hold** until the questions below are answered. We will record the answers here and turn them into an SRS change (v1.2) before writing the code.

| # | Question | Our proposal |
| --- | --- | --- |
| Q1 | May we limit how many active reservations one student can hold? If so, how many? | Yes, 2 |
| Q2 | Should staff be able to override the limit for a specific case? | Not in the first version |
| Q3 | Should a reservation that is not picked up expire automatically? After how long? | Yes, after 24 hours, as a new `Expired` status recorded in history |
| Q4 | Should students wait before re-reserving an item they just cancelled? | Yes, 15 minutes, for the same item only |
| Q5 | Should the existing active reservations above the cap be kept (grandfathered)? | Yes. Apply the cap to new reservations only |

| Decision | By | Date | Notes |
| --- | --- | --- | --- |
| *pending* | | | |
