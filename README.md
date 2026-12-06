# Campus Equipment Lending Desk (CELD) — Group 2

Students reserve campus equipment; lending-desk staff record pickup and return.
Built to CELD SRS v1.1.1, plus the v1.2 reservation rules approved on Day 7 (BR-RES-009 to BR-RES-011), with **Profile B**: a Central Application Service in front of
an Equipment Service and a Reservation Service, with service-unit tests as the main test style.

| Part | Technology | Folder |
| --- | --- | --- |
| Client | React 19 + TypeScript, Vite | `client/` |
| Server | ASP.NET Core Web API, .NET 10 | `server/Celd.Api/` |
| Persistence | Entity Framework Core 10 + PostgreSQL 16 | `server/Celd.Api/Data/` |
| Tests | xUnit, SQLite in-memory (service-unit), Testcontainers PostgreSQL (integration) | `tests/Celd.Tests/` |
| DB mechanism probe | Plain SQL against a throwaway PostgreSQL | `db-probe/` |

> **Status (Day 7, 2026-12-06, revision `dd24556`):** UC-001 to UC-005 complete, plus the approved SRS v1.2 reservation rules
> (cap of 2, 48-hour pickup window, 10-minute cooldown), and browser security headers (CSP, HSTS and others: [docs/security-headers.md](docs/security-headers.md)).
> **120 / 120 tests pass** (68 unit + 52 integration on PostgreSQL 16), and the release image passed end-to-end verification at `23da48e`.
> A fresh clone reproduced the build, tests and running app from this README alone (latest at `23da48e`), and no dependency has a known vulnerability.
> Traceability with executed results: [docs/rtm.md](docs/rtm.md). Day 7 risks: [docs/day7-risk-register.md](docs/day7-risk-register.md).
> Items still open are listed in [docs/rtm.md §3](docs/rtm.md#3-still-open).

---

## 1. Prerequisites

| Tool | Version | Check |
| --- | --- | --- |
| .NET SDK | 10.0.x (confirm against the instructor environment sheet) | `dotnet --version` |
| Node.js | 22 LTS | `node --version` |
| Docker | Any recent version, running | `docker info` |

Docker runs PostgreSQL for local development and for the integration tests.
No Docker? Point both at any PostgreSQL 16 server instead (see section 3 and section 6).

## 2. Start the database

```bash
docker compose up -d          # PostgreSQL 16 on localhost:5432, data kept in a named volume
```

Port 5432 already in use? Set `DB_PORT` (for example `DB_PORT=55432 docker compose up -d`) and use that port in the connection string.

The compose file reads `POSTGRES_PASSWORD` from your shell or a local `.env` file (git-ignored).
Copy [.env.example](.env.example) and replace every value. Example:

```bash
cp .env.example .env     # then edit by hand, or generate a different random value for each key:
for k in POSTGRES_PASSWORD SEED_STUDENT1_PASSWORD SEED_STUDENT2_PASSWORD SEED_STAFF1_PASSWORD; do
  sed -i "s/^$k=.*/$k=$(openssl rand -hex 16)/" .env
done
```

## 3. Configure secrets (never committed)

Seed account names and roles are in `appsettings.json`. Their **passwords** and the **connection string**
live in .NET user-secrets on your machine only:

```bash
cd server/Celd.Api
PG=$(grep POSTGRES_PASSWORD ../../.env | cut -d= -f2)
dotnet user-secrets set "ConnectionStrings:Celd" "Host=localhost;Port=5432;Database=celd;Username=celd;Password=$PG"
dotnet user-secrets set "Seed:Users:0:Password" "<choose a password for student1>"
dotnet user-secrets set "Seed:Users:1:Password" "<choose a password for student2>"
dotnet user-secrets set "Seed:Users:2:Password" "<choose a password for staff1>"
```

**Option B: environment variables** (same settings; they override user-secrets; used by CI and `scripts/clean-checkout.sh`):

```bash
set -a; . ./.env; set +a
export ConnectionStrings__Celd="Host=localhost;Port=5432;Database=celd;Username=celd;Password=$POSTGRES_PASSWORD"
export Seed__Users__0__Password="$SEED_STUDENT1_PASSWORD" Seed__Users__1__Password="$SEED_STUDENT2_PASSWORD" Seed__Users__2__Password="$SEED_STAFF1_PASSWORD"
```

Share demo passwords with your team through a private channel, never in Git, chat logs, or the README (SRS §2.3).
A seed user with no password is skipped with a warning; there is no default password.

## 4. Run

```bash
# Terminal 1 — API on http://localhost:5080
cd server/Celd.Api
dotnet run

# Terminal 2 — client on http://localhost:5173 (proxies /api to the server)
cd client
npm ci             # installs exactly what package-lock.json lists
npm run dev
```

On start the server applies any pending **EF Core migrations** (ADR-004), then seeds 7 equipment items and 3 accounts the first time.
Seeding is **off by default** (`appsettings.json`) and on in Development (`appsettings.Development.json`, used by `dotnet run`).
Anywhere else, set `Seed__Enabled=true` to seed (the production-like stack and the Render setup in docs/deployment.md do).

| User name | Role |
| --- | --- |
| `student1` | Student |
| `student2` | Student |
| `staff1` | Lending Staff |

Set `"Seed:PerformanceData": true` to add the 50-item / 100-history data set for NFR-PERF-001.

Reservation rules (SRS v1.2) are settings in the `Reservations` section of `appsettings.json`. Override them with environment variables such as `Reservations__MaxActivePerStudent`:

| Setting | Default | Rule |
| --- | --- | --- |
| `MaxActivePerStudent` | 2 | BR-RES-009: active (Reserved + Checked out) reservations per student |
| `PickupWindowHours` | 48 | BR-RES-010: a Reserved reservation expires after this long without pickup |
| `CancelCooldownMinutes` | 10 | BR-RES-011: wait before re-reserving an item you cancelled |
| `ExpirySweepSeconds` | 300 | How often the expiry job runs (it also runs at startup) |

### 4a. Production-like run and release verification

The release image (API + built client on one origin) and PostgreSQL, configured as in production
(see [docs/deployment.md](docs/deployment.md)):

```bash
GIT_SHA=$(git rev-parse HEAD) docker compose -f docker-compose.prod.yml up -d --build   # http://localhost:8080
curl -s http://localhost:8080/api/version      # {"commit":"<sha>","environment":"Production",...}
curl -s http://localhost:8080/healthz          # Healthy
```

| Script | What it proves | Output |
| --- | --- | --- |
| `scripts/verify-release.sh` | Builds the image from HEAD on a fresh database. Then: exact SHA, masked production config, Reserve → Pickup → Return, restart with session continuity and persistence, performance on the specified dataset, backup → data loss → restore | `docs/evidence/release-<sha>.md` |
| `scripts/clean-checkout.sh` | AC-13: fresh clone, README steps only, full tests, client build, start, smoke test | `docs/evidence/clean-checkout-<sha>.md` |
| `scripts/smoke.mjs` | Post-deploy lifecycle and after-restart checks against any URL, including the hosted one | stdout (Markdown) |
| `scripts/perf.mjs` | NFR-PERF-001 timings on a running server | stdout (Markdown) |
| `scripts/backup.sh`, `scripts/restore.sh` | Database backup and restore ([docs/recovery.md](docs/recovery.md)) | `backups/` (git-ignored) |

`verify-release.sh` deletes the local `celd-prod` Docker volume first, so it always starts empty.

## 5. How the code maps to the architecture diagram

| Diagram box | Code |
| --- | --- |
| React + TypeScript Client | `client/src/` — `api.ts` (HTTP, CSRF, error types), `pages/` |
| ASP.NET Core API Controllers | `server/Celd.Api/Controllers/` — thin, no rules |
| Authentication & Authorization | `server/Celd.Api/Auth/` — cookie sessions, session revocation, current user |
| Central Application Service | `Application/CentralApplicationService.cs` — entry point, role recheck, delegation |
| Equipment Service | `Application/EquipmentService.cs` — catalog, computed availability |
| Reservation Service | `Application/ReservationService.cs` — create, ownership, transitions, saves |
| History Operations | `Application/HistoryOperations.cs` — builds events, never saves on its own |
| Entity Framework Core | `Data/CeldDbContext.cs` — filtered unique index, concurrency token; `Data/Migrations/` — schema (ADR-004) |
| Relational Database | PostgreSQL 16 |

Where each critical rule is enforced:

| Rule | Where | How |
| --- | --- | --- |
| BR-AUT-001 identity | `Auth/CurrentUser.cs` | User id and role come only from the validated cookie. Request DTOs have no user or role fields. |
| BR-AUT-002 ownership | `ReservationService.CanView` | A Student acting on someone else's reservation gets 404, the same as a missing record. |
| BR-AUT-003 staff-only | `[Authorize(Roles = "Staff")]` + `CentralApplicationService.Require` | Two independent checks. |
| BR-RES-002 one active | `CeldDbContext` filtered unique index `IX_Reservations_OneActivePerItem` | The database rejects the second active row; the service maps it to 409. |
| BR-RES-003 transitions | `ReservationTransitions.Legal` + `CanExpire` | Three user transitions, plus the system transition Reserved → Expired. Everything else is refused. |
| BR-RES-009 cap of 2 | `ReservationPolicy` + student row lock in `ReservationService.CreateAsync` | The lock makes one student's parallel requests run one at a time, so the count is always current. Refused with 409 `reservation_limit_reached`. |
| BR-RES-010 expiry after 48 h | `ReservationExpiryWorker` → `ReservationService.ExpireOverdueAsync` | Each expiry is saved with its `Expired` history event (actor "System"). A pickup arriving at the same moment wins through the `Version` token. |
| BR-RES-011 cooldown of 10 min | `ReservationPolicy` | Uses the student's own recent `Cancelled` event for that item. Refused with 409 `cooldown_active`. |
| Stale updates | `Reservation.Version` concurrency token | A change based on an outdated read gets 409 `stale_state`. |
| BR-RES-004 atomic history | `ReservationService` + `HistoryOperations` | Change and event are saved in **one** `SaveChanges` call, which is one transaction. |
| FR-AUT-002 sign-out | `Auth/SessionCookieEvents.cs` | Sessions are stored server-side; a copied cookie stops working after sign-out. |
| Session continuity | `CeldDbContext.DataProtectionKeys` (ADR-004) | Cookie encryption keys live in PostgreSQL, so restarts and redeploys keep users signed in. |
| Sign-in abuse, flooding | `Http/Operations.cs` `RateLimits` | 10 sign-in attempts and 300 API requests per minute per client IP, then 429. |
| Central service growth | `Unit/ArchitectureGuardrailTests.cs` (ADR-005) | CI fails if the central service gains data access, state, more than 4 dependencies or 15 public methods. |
| NFR-SEC-002 CSRF | `[AutoValidateAntiforgeryToken]` on `AuthController`, `ReservationsController`, `StaffReservationsController` (ADR-003) | Every POST needs the `RequestVerificationToken` header. A missing or invalid token gets a plain 400. |

## 6. Test

```bash
dotnet test tests/Celd.Tests                                          # everything (needs Docker)
dotnet test tests/Celd.Tests --filter "FullyQualifiedName~Unit"       # service-unit only, no Docker needed
dotnet test tests/Celd.Tests --filter "FullyQualifiedName~Integration" --logger "trx;LogFileName=integration.trx"
```

The integration tests start a PostgreSQL 16 container and give **each test its own fresh database**.
Without Docker, point them at any PostgreSQL server you can create databases on:

```bash
export CELD_TEST_POSTGRES="Host=localhost;Port=5432;Username=postgres;Password=<pw>"
```

To keep evidence (NFR-TEST-001), save the results file with the commit it ran on, then add the result to [docs/rtm.md](docs/rtm.md):

```bash
dotnet test tests/Celd.Tests --logger "trx;LogFileName=tests-$(git rev-parse --short HEAD).trx" --results-directory docs/evidence
```

| Folder | Tier | Count @ `dd24556` |
| --- | --- | --- |
| `Unit/` | Service-unit on SQLite, transition table, SRS v1.2 rules (`ReservationPolicyTests`), architecture guardrails | 68 |
| `Integration/` | Real API in memory + PostgreSQL 16: AC-04, AC-10, hardening (`ProductionReadinessTests`), performance gate, SRS v1.2 rules incl. a parallel race for the cap (`ReservationRulesTests`), browser security headers (`SecurityHeadersTests`) | 52 |

**Adding and applying schema changes**

Create a migration after modifying the entity models or database configuration:

```bash
dotnet ef migrations add <Name> --project server/Celd.Api --output-dir Data/Migrations
```
This needs `dotnet tool install -g dotnet-ef`. Test IT-OPS-03 fails if you forget.

This generates migration files but does not modify the database.

To apply pending migrations manually to a specific database:

```bash
dotnet ef database update --project server/Celd.Api --connection "YOUR_CONNECTION_STRING"
```

The `--connection` option overrides the connection string configured by the design-time DbContext factory.

**Important:** CELD normally applies pending migrations automatically when the API starts (ADR-004). Manual execution is generally unnecessary for the normal single-instance deployment. Use the manual command when you intentionally need to apply migrations yourself, such as during database maintenance.

Never commit connection strings containing credentials.

Database mechanism probe (no .NET needed, needs PostgreSQL server binaries):

```bash
db-probe/run-probe.sh
```

The manual end-to-end procedure (NFR-TEST-002) is in [docs/acceptance-procedure.md](docs/acceptance-procedure.md).

## 7. API summary

All errors are `application/problem+json` with `status`, `title`, `detail`, `category`
(`Validation`, `Unauthenticated`, `Forbidden`, `NotFound`, `Conflict`, `RateLimited` (429), or `ServerError`) and `errorCode`.

| Method | Path | Who | Notes |
| --- | --- | --- | --- |
| GET | `/api/equipment?search=&category=` | Anyone | Case-insensitive name search |
| GET | `/api/equipment/categories` | Anyone | |
| GET | `/api/equipment/{id}` | Anyone | 404 `equipment_not_found` |
| GET | `/api/auth/csrf` | Anyone | Fetch again after sign-in/out |
| POST | `/api/auth/login` | Anyone | 401 `invalid_credentials` for any bad credential |
| POST | `/api/auth/logout` | Signed in | Revokes the server-side session |
| GET | `/api/auth/me` | Signed in | |
| POST | `/api/reservations` `{ equipmentItemId }` | Student | 201, or 409 `item_unavailable`, `reservation_limit_reached` (BR-RES-009) or `cooldown_active` (BR-RES-011). Reserved reservations include `pickupByUtc` |
| GET | `/api/reservations/mine` | Student | |
| GET | `/api/reservations/{id}` and `/history` | Owner or Staff | 404 for other students |
| POST | `/api/reservations/{id}/cancel` | Owning Student | 409 `invalid_transition` / `stale_state` |
| POST | `/api/reservations/{id}/pickup` | Staff | |
| POST | `/api/reservations/{id}/return` | Staff | |
| GET | `/api/staff/reservations?status=` | Staff | `Reserved`, `CheckedOut`, `Returned`, `Cancelled` or `Expired`; otherwise 400 `invalid_status_filter` |
| GET | `/api/version` | Anyone | Running commit SHA and environment (AC-15) |
| GET | `/healthz` | Anyone | `Healthy` when the database is reachable; not rate limited |

There is no DELETE endpoint (BR-RES-008).

## 8. Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `ConnectionStrings:Celd is not configured` | Run the user-secrets commands in section 3. |
| 429 `rate_limited` | More than 10 sign-ins or 300 API calls in a minute from one IP. Wait a minute, or raise `RateLimiting:*:PermitLimit`. Behind a proxy, set `ForwardedHeaders__Enabled=true` or every user shares one limit. |
| `relation "..." already exists` at startup | A database made by an old build. Current builds baseline it automatically (ADR-004). If it persists, restore a backup ([docs/recovery.md](docs/recovery.md)). |
| Sign-in always fails | That seed user had no password when the database was first seeded. Set it, then drop the `celd` database (or `docker compose down -v`) and restart. |
| Every POST returns 400 `Bad Request` | Missing or stale CSRF token. Send it in the `RequestVerificationToken` header, and call `/api/auth/csrf` again after sign-in or sign-out. `api.ts` does this; custom scripts must too. |
| Integration tests fail to start | Docker is not running. Start it, or set `CELD_TEST_POSTGRES`. |
| `db-probe/run-probe.sh` loads nothing when run as root | The `postgres` account must be able to read `db-probe/schema.sql`. Run it from a folder that account can read. |

## 9. Known limitations (Day 7)

- **Open items with owners** are tracked in [docs/rtm.md §3](docs/rtm.md#3-still-open): witnessed manual procedure (AC-11), CI run URLs for the defect demo (AC-14), hosted Render verification (AC-15) and an Observatory rescan after deploy, the approver name, and rotating the database password that is still in Git history.
- Expiry runs every 5 minutes, so a reservation can stay Reserved for up to 5 minutes after its pickup deadline (BR-RES-010).
- There is no staff override for the reservation cap (stakeholder question Q2 was settled as "not in the first version").
- Migrations run at application startup. Fine for one instance; with several, run them as a separate deploy step (ADR-004).
- Every authenticated request checks the session table, which costs one indexed query per request.
- The client has no automated browser test yet; NFR-TEST-002 uses the witnessed manual procedure for now.
- The Staff queue defaults to "All statuses" (SRS question Q6 still open).

## 10. Architecture decisions

- [ADR-001](docs/adr/ADR-001-central-application-service.md) — Profile B architecture (Week 1; kept as originally decided).
- [ADR-002](docs/adr/ADR-002-postgresql-sessions-and-test-strategy.md) — PostgreSQL, server-side sessions, two-tier tests (Week 2).
- [ADR-003](docs/adr/ADR-003-csrf-by-annotation.md) — CSRF declared by annotation only.
- [ADR-004](docs/adr/ADR-004-migrations-key-persistence-and-recovery.md) — EF Core migrations, database-stored keys, tested recovery (Day 7).
- [ADR-005](docs/adr/ADR-005-central-service-growth-guardrails.md) — Profile B disadvantages and guardrails for the central service (Day 7).

Other documents: [rtm.md](docs/rtm.md) · [day7-risk-register.md](docs/day7-risk-register.md) · [deployment.md](docs/deployment.md) · [recovery.md](docs/recovery.md) · [ci-quality-gates.md](docs/ci-quality-gates.md) · [acceptance-procedure.md](docs/acceptance-procedure.md)
