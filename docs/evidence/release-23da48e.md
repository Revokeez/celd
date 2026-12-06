# Release verification — `23da48e`

| Field | Value |
| --- | --- |
| Commit | `23da48ec844afcda4919046d05c9ec20e9b6f38b` |
| Started (UTC) | 2026-12-06T22:57:23Z |
| Host | MINGW64_NT-10.0-26200 3.6.6-1cdd4371.x86_64, Docker 29.9.2 |
| Stack | `docker-compose.prod.yml`: release image built from this commit + PostgreSQL 16 (persistent volume) |
| Script | `scripts/verify-release.sh` |

## 1. Build and deploy from a clean database

```text
$ docker image inspect celd:23da48ec844afcda4919046d05c9ec20e9b6f38b --format '{{index .Config.Labels "org.opencontainers.image.revision"}}'
23da48ec844afcda4919046d05c9ec20e9b6f38b
$ curl -s http://localhost:8080/api/version
{"commit":"23da48ec844afcda4919046d05c9ec20e9b6f38b","environment":"Production","startedAtUtc":"2026-12-06T22:57:39.4865098Z"}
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
Build__Commit=23da48ec844afcda4919046d05c9ec20e9b6f38b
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
Time (UTC): 2026-12-06T22:57:40.252Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `23da48ec844afcda4919046d05c9ec20e9b6f38b`, expected `23da48ec844afcda4919046d05c9ec20e9b6f38b` |
| 3 | Environment is Production | PASS | Production |
| 4 | Visitor lists the catalog | PASS | 50 items |
| 5 | At least four items are available for the test | PASS | 50 available |
| 6 | Wrong password is refused | PASS | 401 invalid_credentials |
| 7 | student1 signs in | PASS |  |
| 8 | Session cookie attributes | PASS | celd.session: path=/; secure; samesite=strict; httponly |
| 9 | staff1 signs in | PASS |  |
| 10 | student2 signs in | PASS |  |
| 11 | Reserve LAP-001 | PASS | reservation 02b0a5b9-4996-4818-b963-124d7359becb |
| 12 | Second student cannot reserve the same item | PASS | 409 item_unavailable |
| 13 | Second student cannot read the first student's reservation | PASS | 404 |
| 14 | Student cannot record a pickup | PASS | 403 |
| 15 | POST without a CSRF token is refused (NFR-SEC-002) | PASS | 400 |
| 16 | Staff records pickup | PASS | CheckedOut |
| 17 | Staff records return | PASS | Returned |
| 18 | History has one event per change | PASS | Created -> PickedUp -> Returned |
| 19 | Item is available again after return | PASS |  |
| 20 | Reserve ACC-001 and keep it for the restart check | PASS | reservation 80d4f180-297c-44a1-b2ce-b599d6d91348 |
| 21 | Reserved reservation shows its pickup deadline (BR-RES-010) | PASS | 2026-12-08T22:57:40.853997Z |
| 22 | Second active reservation (CAM-002) is allowed | PASS |  |
| 23 | Third active reservation is refused (BR-RES-009, cap 2) | PASS | 409 reservation_limit_reached |
| 24 | Cancel CAM-002 | PASS |  |
| 25 | Re-reserving a just-cancelled item waits (BR-RES-011) | PASS | 409 cooldown_active |
| 26 | Security headers on GET / | PASS | 8 headers correct (status 200) |
| 27 | Security headers on GET /api/no-such-endpoint | PASS | 8 headers correct (status 404) |
| 28 | API responses are not cacheable and do not name the app server | PASS | cache-control: no-store; server: (none) |

Saved student1's cookies and reservation ids to a local state file for the after-restart check (not committed).

All checks passed.

## 4. Restart: session continuity and persistent data

```text
$ docker compose restart app
 Container celd-prod-app-1 Started 
```
## Smoke: after restart

Target: http://localhost:8080  
Time (UTC): 2026-12-06T22:57:44.028Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `23da48ec844afcda4919046d05c9ec20e9b6f38b`, expected `23da48ec844afcda4919046d05c9ec20e9b6f38b` |
| 3 | Environment is Production | PASS | Production |
| 4 | Session from before the restart still works (no sign-in) | PASS | 200 Student One |
| 5 | Reservation made before the restart is still Reserved | PASS | 80d4f180-297c-44a1-b2ce-b599d6d91348 |
| 6 | Completed reservation still has its 3 history events | PASS | 3 events |
| 7 | CSRF-protected change works with the old session | PASS | Cancelled |

All checks passed.

## 5. Performance (AC-16, NFR-PERF-001)

### NFR-PERF-001 performance run

| Field | Value |
| --- | --- |
| Target | http://localhost:8080 |
| Running commit (/api/version) | `23da48ec844afcda4919046d05c9ec20e9b6f38b` (Production) |
| Time (UTC) | 2026-12-06T22:57:44.803Z |
| Client machine | 13th Gen Intel(R) Core(TM) i7-13650HX, 20 logical cores, 63.8 GiB RAM, Windows_NT 10.0.26200, Node v24.14.0 |
| Dataset | 50 equipment items, 103 historical reservations (103 total) — required ≥ 50 / ≥ 100: **met** |
| Method | 1 warm-up (ignored) + 10 sequential timed requests per URL, signed in as staff1, time to last byte |

| Request | Min (ms) | Median (ms) | Slowest (ms) | Limit (ms) | Result |
| --- | --- | --- | --- | --- | --- |
| `GET /api/equipment?pageSize=100` | 3.9 | 4.6 | 5.2 | 2000 | PASS |
| `GET /api/equipment?search=item&category=Audio` | 3.9 | 4.2 | 5.0 | 2000 | PASS |
| `GET /api/staff/reservations` | 3.7 | 4.4 | 5.3 | 2000 | PASS |

**Overall: PASS**

## 6. Backup and restore drill

```text
Before backup:        Reservations=103 HistoryEvents=273 DataProtectionKeys=1
$ scripts/backup.sh  -> backups/celd-20261206T225745Z.dump (30941 bytes, pg_restore --list OK)
Simulated data loss:  Reservations=0 HistoryEvents=0
$ scripts/restore.sh backups/celd-20261206T225745Z.dump
After restore:        Reservations=103 HistoryEvents=273 DataProtectionKeys=1
Migrations recorded:  20261206172918_InitialCreate, 20261206172924_AddDataProtectionKeys, 20261206180504_SystemActorForExpiry
$ curl -s http://localhost:8080/healthz
Healthy
```
**Restore verified: every row count matches the backup.**

## Result

All sections passed. Finished (UTC) 2026-12-06T22:57:53Z.
