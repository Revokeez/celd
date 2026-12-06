# Day 7 production risk register — Group 2 (Profile B)

**Baseline:** CELD SRS v1.1.1, changed to **v1.2** by the approved rules in §3 · **Revisions:** findings at `10637ab`, R1/R2 mitigations at `d22442b` · **Date:** 2026-12-06
**Evidence:** [tests-10637ab.trx](evidence/tests-10637ab.trx) (95/95, findings) · [tests-d22442b.trx](evidence/tests-d22442b.trx) (114/114, mitigations) · [release-d6cb908.md](evidence/release-d6cb908.md) (release verification of the current revision `d6cb908`)

**Rule followed:** a mitigation that changes a business requirement (who may reserve what, when, and how often) was **proposed, not implemented**, until the stakeholder approved it. The approval for R1 and R2 was given on 2026-12-06 (§3), and only then was the code written (`d22442b`). Mitigations that change no business rule (rate limiting, migrations, backups, guardrails) are implemented and verified.

**Scoring.** Likelihood (L) and Impact (I) are each rated 1-3. Priority = L × I: 7-9 high, 4-6 medium, 1-3 low.

## 1. Summary

| ID | Risk | L | I | Priority | Changes a business rule? | Status |
| --- | --- | --- | --- | --- | --- | --- |
| R1 | Equipment monopolization through excessive reservations | 3 | 3 | **9 High** | Yes | **Approved and implemented** (`d22442b`): cap of 2 |
| R2 | Abandoned reservations and reserve/cancel cycling | 3 | 2 | **6 Medium** | Yes | **Approved and implemented** (`d22442b`): 48 h expiry, 10 min cooldown |
| R3 | Authentication abuse and excessive API requests | 2 | 3 | **6 Medium** | No | **Implemented and verified** |
| R4 | Schema evolution, backup restoration, deployment recovery | 2 | 3 | **6 Medium** | No | **Implemented and verified** |
| R5 | Uncontrolled growth of the Central Application Service | 3 | 2 | **6 Medium** | No | **Guardrails implemented and enforced in CI** |

R1 ranks first because it has no technical barrier at all (any student, one click per item), and it makes the desk useless for everyone else.

## 2. Findings

### R1 — Equipment monopolization (priority 9)

**Finding (executed at `10637ab`).** `Finding_R1_one_student_can_hold_every_item_at_once` (integration, PostgreSQL): student1 reserved all 7 items; student2 then saw **0 available**. The test log at `10637ab` says: *"student1 holds 7 of 7 items; available to student2: 0"*. The SRS sets no per-student limit, so this is correct behaviour under v1.1.1, and that is exactly the risk.

**Options.**

| Option | Pros | Cons |
| --- | --- | --- |
| A. Cap on active reservations per student (e.g. 2) | Simple, predictable, easy to explain | Needs a number. Rare legitimate multi-item needs are blocked |
| B. One active reservation per student per category | Fair across kinds of equipment | More complex. A kit needing two categories is still allowed, a kit needing two of one is not |
| C. Staff approval for more than N | Flexible | Adds staff workload and a new state to the lifecycle (bigger SRS change) |
| D. Monitoring only (report heavy users to staff) | No rule change | Does not prevent anything |

**Selected and approved: A, a cap of 2 active (Reserved + CheckedOut) reservations per student** (new rule BR-RES-009). It is the smallest rule change that removes the risk. It fits the existing model and does not touch the lifecycle.
**Implemented (`d22442b`):**
- `ReservationPolicy.CheckNewReservationAsync`, called by `ReservationService.CreateAsync` (not the central service, see ADR-005), returns 409 `reservation_limit_reached`.
- Under concurrency, the create transaction first locks the student's row (`SELECT … FOR NO KEY UPDATE`). Two requests from the same student therefore run one after the other, and the second one counts the first one's reservation.
- The limit is the `Reservations:MaxActivePerStudent` setting.

**Verification (executed at `d22442b`):**
- Unit: UT-POL-01 to UT-POL-03 (third reservation refused; checked-out items count until returned; the limit follows configuration).
- Integration: IT-POL-01 (student1 holds 2 and the 5 other items stay available to student2, where before 0 stayed available).
- IT-POL-02 sends 7 parallel requests from one student, and exactly 2 succeed. **Negative control:** with the row lock removed, all 7 succeeded in 3 of 3 runs, so the test really detects the race.
- The smoke test (release verification) checks that a third reservation gets 409.

### R2 — Abandoned reservations and reserve/cancel cycling (priority 6)

**Finding (executed at `10637ab`).** `Finding_R2_reserve_cancel_cycles_are_unlimited_and_reservations_never_expire`: 20 reserve/cancel cycles in a row were all accepted (41 history rows for one item). A reservation backdated 30 days still blocked the item: student2 got 409 `item_unavailable`. Nothing ever releases a reservation that is never picked up.

**Options.**

| Option | Pros | Cons |
| --- | --- | --- |
| A. Expire Reserved after N hours without pickup (new `Expired` status, system actor) | Releases items automatically, keeps history | New status and transition (BR-RES-003 change). Needs a background job |
| B. Staff can cancel a stale reservation by hand | Small change | Relies on staff noticing. New staff transition |
| C. Cooldown: no re-reserving the same item within M minutes of cancelling it | Stops cycling | Annoying after an honest mistake. Does not help with abandonment |
| D. Daily limit on cancellations per student | Stops cycling | Another number to agree |

**Selected and approved:**
- **A with a pickup window of 48 hours** (new rule BR-RES-010). This fixes the larger harm, items locked forever.
- **C with a 10-minute cooldown on the same item** (new rule BR-RES-011). This is cheap and targets cycling.

The stakeholder chose 48 hours and 10 minutes, instead of the 24 hours and 15 minutes we first proposed.

**Implemented (`d22442b`):**
- **Expiry.** A new `Expired` status, and a system transition Reserved → Expired that no user can trigger.
- **Background job.** `ReservationExpiryWorker` runs at startup and then every 5 minutes (`Reservations:ExpirySweepSeconds`). It saves each expiry together with its `Expired` history event (BR-RES-004).
- **System actor.** The history event has no human actor and is shown as "System". Migration `SystemActorForExpiry` allows this.
- **Concurrency.** The `Version` token lets a pickup that arrives at the same moment win cleanly.
- **Deadline shown.** Reserved reservations show a "Pick up by" time (`pickupByUtc`).
- **Cooldown.** It is checked from the student's own recent `Cancelled` history event for that item, and refused with 409 `cooldown_active`. Other students and other items are not affected, and returning an item starts no cooldown.

**Verification (executed at `d22442b`):**
- Unit: UT-POL-04 to UT-POL-09. The cooldown blocks for 10 minutes, then allows. The expiry happens at exactly 48 hours and not at 47. Checked-out reservations never expire. Expired is final. An expired reservation frees a cap slot.
- Integration:
  - IT-POL-03: cooldown over HTTP.
  - IT-POL-04: a reservation 49 hours old expires, while one 47 hours old does not. The history reads Created → Expired by "System". student2 can then reserve the item, and staff can filter by Expired.
  - IT-POL-05: the background job expires the reservation on its own.
  - IT-POL-06: the database row has no actor.
- The smoke test checks the cooldown and the pickup deadline.

**Known limit:** a reservation can stay Reserved for up to one sweep interval (5 minutes) after its deadline.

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
- [release-d6cb908.md](evidence/release-d6cb908.md) §6: backup, simulated loss of all rows, restore, and identical row counts (103 reservations, 273 history events, 1 key).

**Residual risk:** the drill runs against the local production-like stack and in CI. On Render, the managed PostgreSQL's own backups depend on the plan (free databases have none). The `pg_dump` procedure in recovery.md must be run on a schedule by a team member.

### R5 — Uncontrolled growth of the Central Application Service (priority 6) — guardrails implemented

**Finding.** Profile B funnels every use case through one class. Disadvantages D1-D7 are in [ADR-005](adr/ADR-005-central-service-growth-guardrails.md). Without a check, the R1/R2 mitigations would most likely be added to that class.
**Mitigation:** the ADR-005 rules (orchestration only, at most 4 dependencies, at most 15 public methods, controllers only through the central service, no cycles), a defined home for new logic, and a split plan.
**Verification (executed):** `ArchitectureGuardrailTests` AG-01 to AG-05 pass at `10637ab` and again at `d6cb908`, and they run in the CI unit tier. Example: adding a `CeldDbContext` parameter to the central service fails AG-01.
**First real test of the guardrails (`d22442b`):** the R1/R2 rules went into a new `ReservationPolicy` class used by `ReservationService`. The central service gained no methods and no dependencies, and AG-01 to AG-05 still pass.

## 3. Stakeholder approval (R1, R2) — SRS v1.2

The questions were put to the stakeholder before any code was written. The answers below are now SRS v1.2 rules.

| # | Question | Our proposal | Decision |
| --- | --- | --- | --- |
| Q1 | May we limit how many active reservations one student can hold? If so, how many? | Yes, 2 | **Yes, 2** (BR-RES-009) |
| Q2 | Should staff be able to override the limit for a specific case? | Not in the first version | Not decided separately; implemented as proposed (no override) |
| Q3 | Should a reservation that is not picked up expire automatically? After how long? | Yes, after 24 hours | **Yes, after 48 hours**, new `Expired` status (BR-RES-010) |
| Q4 | Should students wait before re-reserving an item they just cancelled? | Yes, 15 minutes, same item | **Yes, 10 minutes**, same item only (BR-RES-011) |
| Q5 | Should existing active reservations above the cap be kept (grandfathered)? | Yes | Not decided separately; implemented as proposed (the cap applies when reserving, existing reservations are untouched) |

| Decision | By | Date | Notes |
| --- | --- | --- | --- |
| Approve R1 and R2 mitigations with the values above | Stakeholder (confirmed to the team; add the approver's name) | 2026-12-06 | Implemented in `d22442b`. All values are settings (`Reservations` section), so a later change needs no code change |

**SRS v1.2 rule text**

- **BR-RES-009** A Student may hold at most 2 Active Reservations at a time. A new reservation beyond the limit is refused, and nothing is saved.
- **BR-RES-010** A Reserved reservation not picked up within 48 hours of creation is changed to Expired by the system. A History Event "Expired" is recorded with no human actor. Expired is final, and the item becomes available again.
- **BR-RES-011** A Student who cancels a reservation may not reserve the same item again until 10 minutes after the cancellation. Other students and other items are not affected.
- **BR-RES-003 (amended)** The legal transitions are the three user transitions plus the system transition Reserved → Expired.
