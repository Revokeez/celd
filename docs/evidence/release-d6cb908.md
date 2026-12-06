# Release verification — `d6cb908`

| Field | Value |
| --- | --- |
| Commit | `d6cb908f5397705cb10e82c7b662b9035e82960d` |
| Started (UTC) | 2026-12-06T18:27:09Z |
| Host | MINGW64_NT-10.0-26200 3.6.6-1cdd4371.x86_64, Docker 29.9.2 |
| Stack | `docker-compose.prod.yml`: release image built from this commit + PostgreSQL 16 (persistent volume) |
| Script | `scripts/verify-release.sh` |

## 1. Build and deploy from a clean database

```text
$ docker image inspect celd:d6cb908f5397705cb10e82c7b662b9035e82960d --format '{{index .Config.Labels "org.opencontainers.image.revision"}}'
d6cb908f5397705cb10e82c7b662b9035e82960d
$ curl -s http://localhost:8080/api/version
{"commit":"d6cb908f5397705cb10e82c7b662b9035e82960d","environment":"Production","startedAtUtc":"2026-12-06T18:29:20.0502407Z"}
$ docker compose logs app | grep -i -E 'migration|seeded|listening'
      SELECT "MigrationId", "ProductVersion"
      FROM "__EFMigrationsHistory"
      ORDER BY "MigrationId";
info: Migrations[0]
      Applying 3 migration(s): 20261206172918_InitialCreate, 20261206172924_AddDataProtectionKeys, 20261206180504_SystemActorForExpiry
      SELECT "MigrationId", "ProductVersion"
      FROM "__EFMigrationsHistory"
      ORDER BY "MigrationId";
info: Microsoft.EntityFrameworkCore.Migrations[20402]
      Applying migration '20261206172918_InitialCreate'.
info: Microsoft.EntityFrameworkCore.Migrations[20402]
      Applying migration '20261206172924_AddDataProtectionKeys'.
info: Microsoft.EntityFrameworkCore.Migrations[20402]
      Applying migration '20261206180504_SystemActorForExpiry'.
      Seeded 7 equipment items.
      Seeded Student account student1.
      Seeded Student account student2.
      Seeded Staff account staff1.
      Now listening on: http://[::]:10000
```

## 2. Production configuration (values of secrets masked)

```text
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_HTTP_PORTS=8080
ASPNETCORE_URLS=http://+:10000
AllowedHosts=localhost
Build__Commit=d6cb908f5397705cb10e82c7b662b9035e82960d
ConnectionStrings__Celd=Host=db;Port=5432;Database=celd;Username=celd;Password=*****
Seed__Enabled=true
Seed__PerformanceData=true
Seed__Users__0__Password=*****
Seed__Users__1__Password=*****
Seed__Users__2__Password=*****
$ curl -s -D - -o /dev/null http://localhost:8080/api/auth/csrf | grep -i set-cookie   # CSRF cookie; the session cookie's Secure flag is checked in section 3
Set-Cookie: .AspNetCore.Antiforgery.cnho2RAK7DU=<value>; path=/; samesite=strict; httponly
$ curl -s http://localhost:8080/api/does-not-exist   # no stack traces, problem+json
{"type":"https://httpstatuses.io/404","title":"Not found.","status":404,"detail":"No such API endpoint.","category":"NotFound","errorCode":"not_found"}
```

## 3. Deployed reservation lifecycle

## Smoke: lifecycle

Target: http://localhost:8080  
Time (UTC): 2026-12-06T18:29:20.837Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `d6cb908f5397705cb10e82c7b662b9035e82960d`, expected `d6cb908f5397705cb10e82c7b662b9035e82960d` |
| 3 | Environment is Production | PASS | Production |
| 4 | Visitor lists the catalog | PASS | 50 items |
| 5 | At least four items are available for the test | PASS | 50 available |
| 6 | Wrong password is refused | PASS | 401 invalid_credentials |
| 7 | student1 signs in | PASS |  |
| 8 | Session cookie attributes | PASS | celd.session: path=/; secure; samesite=strict; httponly |
| 9 | staff1 signs in | PASS |  |
| 10 | student2 signs in | PASS |  |
| 11 | Reserve LAP-001 | PASS | reservation 91448218-c628-4bb1-875b-bb05d7bb2f85 |
| 12 | Second student cannot reserve the same item | PASS | 409 item_unavailable |
| 13 | Second student cannot read the first student's reservation | PASS | 404 |
| 14 | Student cannot record a pickup | PASS | 403 |
| 15 | POST without a CSRF token is refused (NFR-SEC-002) | PASS | 400 |
| 16 | Staff records pickup | PASS | CheckedOut |
| 17 | Staff records return | PASS | Returned |
| 18 | History has one event per change | PASS | Created -> PickedUp -> Returned |
| 19 | Item is available again after return | PASS |  |
| 20 | Reserve ACC-001 and keep it for the restart check | PASS | reservation b8bbc01c-794b-44e4-b320-051b1f1ab6b8 |
| 21 | Reserved reservation shows its pickup deadline (BR-RES-010) | PASS | 2026-12-08T18:29:21.460043Z |
| 22 | Second active reservation (CAM-002) is allowed | PASS |  |
| 23 | Third active reservation is refused (BR-RES-009, cap 2) | PASS | 409 reservation_limit_reached |
| 24 | Cancel CAM-002 | PASS |  |
| 25 | Re-reserving a just-cancelled item waits (BR-RES-011) | PASS | 409 cooldown_active |

Saved student1's cookies and reservation ids to a local state file for the after-restart check (not committed).

All checks passed.

## 4. Restart: session continuity and persistent data

```text
$ docker compose restart app
 Container celd-prod-app-1 Started 
```
## Smoke: after restart

Target: http://localhost:8080  
Time (UTC): 2026-12-06T18:29:24.660Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `d6cb908f5397705cb10e82c7b662b9035e82960d`, expected `d6cb908f5397705cb10e82c7b662b9035e82960d` |
| 3 | Environment is Production | PASS | Production |
| 4 | Session from before the restart still works (no sign-in) | PASS | 200 Student One |
| 5 | Reservation made before the restart is still Reserved | PASS | b8bbc01c-794b-44e4-b320-051b1f1ab6b8 |
| 6 | Completed reservation still has its 3 history events | PASS | 3 events |
| 7 | CSRF-protected change works with the old session | PASS | Cancelled |

All checks passed.

## 5. Performance (AC-16, NFR-PERF-001)

### NFR-PERF-001 performance run

| Field | Value |
| --- | --- |
| Target | http://localhost:8080 |
| Running commit (/api/version) | `d6cb908f5397705cb10e82c7b662b9035e82960d` (Production) |
| Time (UTC) | 2026-12-06T18:29:25.427Z |
| Client machine | 13th Gen Intel(R) Core(TM) i7-13650HX, 20 logical cores, 63.8 GiB RAM, Windows_NT 10.0.26200, Node v24.14.0 |
| Dataset | 50 equipment items, 103 historical reservations (103 total) — required ≥ 50 / ≥ 100: **met** |
| Method | 1 warm-up (ignored) + 10 sequential timed requests per URL, signed in as staff1, time to last byte |

| Request | Min (ms) | Median (ms) | Slowest (ms) | Limit (ms) | Result |
| --- | --- | --- | --- | --- | --- |
| `GET /api/equipment?pageSize=100` | 4.1 | 4.5 | 5.6 | 2000 | PASS |
| `GET /api/equipment?search=item&category=Audio` | 4.0 | 4.3 | 5.2 | 2000 | PASS |
| `GET /api/staff/reservations` | 4.2 | 4.5 | 4.9 | 2000 | PASS |

**Overall: PASS**

## 6. Backup and restore drill

```text
Before backup:        Reservations=103 HistoryEvents=273 DataProtectionKeys=1
$ scripts/backup.sh  -> backups/celd-20261206T182926Z.dump (30953 bytes, pg_restore --list OK)
Simulated data loss:  Reservations=0 HistoryEvents=0
$ scripts/restore.sh backups/celd-20261206T182926Z.dump
After restore:        Reservations=103 HistoryEvents=273 DataProtectionKeys=1
Migrations recorded:  20261206172918_InitialCreate, 20261206172924_AddDataProtectionKeys, 20261206180504_SystemActorForExpiry
$ curl -s http://localhost:8080/healthz
Healthy
```
**Restore verified: every row count matches the backup.**

## Result

All sections passed. Finished (UTC) 2026-12-06T18:29:34Z.
