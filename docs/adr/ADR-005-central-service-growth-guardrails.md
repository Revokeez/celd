# ADR-005: Disadvantages of Profile B and guardrails against a god-class Central Application Service

**Status:** Accepted (Day 7, 2026-12-06). Expands ADR-001's consequence "(−) Risk that the Central Application Service grows into a god class". Day 7 risk R5.

## Context

Day 6 feedback asked for a fuller account of Profile B's disadvantages and for a concrete way to stop `CentralApplicationService` from collecting responsibilities as the application grows. The Day 7 risks make this urgent. Almost every proposed mitigation (reservation caps, expiry, cooldowns, quotas) is the kind of logic that tends to land in "the one class every request passes through".

## Disadvantages of Profile B, as observed in this codebase

| # | Disadvantage | Evidence here | Severity |
| --- | --- | --- | --- |
| D1 | **Pass-through indirection.** Most of the 11 public methods only check a role and delegate in one line. Every new use case changes three files: controller, central service, domain service. | `CentralApplicationService.cs` | Medium: slower changes, more review |
| D2 | **God-class gravity.** The single entry point is the easiest place to add a quota check, an audit call or a notification. Each addition looks small, but together they turn the class into the place where all the rules live. | Day 7 R1/R2 mitigations would naturally go here | **High** over time |
| D3 | **Duplicated authorization.** Roles are checked by `[Authorize(Roles=...)]` and again by `Require`. The two checks can drift apart. | Finding F2 | Medium (both are tested) |
| D4 | **Shared constructor.** A dependency added for one use case is built for every request and must be supplied in every unit test. | `UnitSupport.ServiceHarness.As` builds all of them | Low today, grows linearly |
| D5 | **Merge-conflict hotspot.** Every feature edits the same file. | Team workflow | Medium with more developers |
| D6 | **Transaction boundaries cannot span services.** Atomicity lives in `ReservationService.SaveChanges`. A central method that coordinates two services cannot make them atomic without leaking EF into the central layer. | BR-RES-004 design | Medium for future features |
| D7 | **"Unit-test emphasis" does not remove the integration tier.** SQLite service tests cannot prove concurrency or atomicity, so Docker/PostgreSQL tests are still mandatory. That makes CI slower and more complex. | ADR-002, finding F9 | Medium |

What Profile B still gives us, and why we keep it: one auditable place for caller resolution and role rechecks, rules with exactly one home (a short RTM), and fast service tests (53 unit tests, no Docker).

## Decision: guardrails, enforced by CI

**Rules for `CentralApplicationService`:**

1. It **orchestrates only**: resolve the caller, recheck the role, delegate, map not-found. It holds no business rules, no queries and no state.
2. Its dependencies are limited to `ICurrentUserAccessor` and `*Service` types in `Celd.Api.Application`. It never takes a DbContext, `HttpContext`, `IConfiguration` or a logger. **Budget: 4 dependencies.**
3. **Budget: 15 public methods**, roughly one per use-case operation (11 today).
4. Controllers call *only* the central service, never domain services or the DbContext. Domain services never call back into it.

**Enforcement:** `tests/Celd.Tests/Unit/ArchitectureGuardrailTests.cs` (AG-01 to AG-05) runs in the unit tier on every CI run. A change that breaks a rule fails the build. You may raise a budget, but only in the same pull request as an update to this ADR that explains why.

**Where new logic goes instead:**

| New kind of logic | Home | Example |
| --- | --- | --- |
| A rule about reservations | `ReservationService` or a policy class it calls | Per-student cap (R1): **done in `d22442b`** as `ReservationPolicy`, called by `ReservationService.CreateAsync` |
| A time-based rule | A policy class with `TimeProvider`, used by the domain service, plus a background job if needed | Expiry (R2): **done in `d22442b`** as `ReservationExpiryWorker` → `ReservationService.ExpireOverdueAsync`, with the pickup window from `ReservationPolicy` |
| Cross-cutting HTTP protection | Middleware | Rate limiting (R3), already done this way |
| A new area of the product | A new domain service, plus methods on the central service within budget | |

**Split plan when a budget is reached:** replace the single class with one facade per area: `CatalogApplicationService`, `StudentReservationService` and `StaffDeskService`. They share a small `CallerContext` helper for caller resolution and the role recheck. Controllers already map one-to-one to these areas, so the split is mechanical, and the AG tests carry over to each facade.

## Consequences

- (+) Growth is visible and stopped at review time, not discovered in a later audit.
- (+) The Day 7 mitigations have a defined home that does not make the central service bigger. Shown in practice at `d22442b`: three new business rules, and `CentralApplicationService` gained no methods and no dependencies (AG-01 to AG-05 pass).
- (−) Reflection-based tests check structure, not intent. A rule hidden inside a delegating one-liner would not be caught, so code review is still needed.
- (−) The budgets are judgement calls. They are kept small on purpose so the conversation happens early.
