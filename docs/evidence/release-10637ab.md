# Release verification — `10637ab`

| Field | Value |
| --- | --- |
| Commit | `10637ab0efacf60dfc6fa91692ce9d22e34f2147` |
| Started (UTC) | 2026-12-06T17:40:50Z |
| Host | MINGW64_NT-10.0-26200 3.6.6-1cdd4371.x86_64, Docker 29.9.2 |
| Stack | `docker-compose.prod.yml`: release image built from this commit + PostgreSQL 16 (persistent volume) |
| Script | `scripts/verify-release.sh` |

## 1. Build and deploy from a clean database

```text
$ docker image inspect celd:10637ab0efacf60dfc6fa91692ce9d22e34f2147 --format '{{index .Config.Labels "org.opencontainers.image.revision"}}'
10637ab0efacf60dfc6fa91692ce9d22e34f2147
$ curl -s http://localhost:8080/api/version
{"commit":"10637ab0efacf60dfc6fa91692ce9d22e34f2147","environment":"Production","startedAtUtc":"2026-12-06T17:41:02.6643577Z"}
$ docker compose logs app | grep -i -E 'migration|seeded|listening'
      SELECT "MigrationId", "ProductVersion"
      FROM "__EFMigrationsHistory"
      ORDER BY "MigrationId";
info: Migrations[0]
      Applying 2 migration(s): 20261206172918_InitialCreate, 20261206172924_AddDataProtectionKeys
      SELECT "MigrationId", "ProductVersion"
      FROM "__EFMigrationsHistory"
      ORDER BY "MigrationId";
info: Microsoft.EntityFrameworkCore.Migrations[20402]
      Applying migration '20261206172918_InitialCreate'.
info: Microsoft.EntityFrameworkCore.Migrations[20402]
      Applying migration '20261206172924_AddDataProtectionKeys'.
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
Build__Commit=10637ab0efacf60dfc6fa91692ce9d22e34f2147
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
Time (UTC): 2026-12-06T17:41:03.469Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `10637ab0efacf60dfc6fa91692ce9d22e34f2147`, expected `10637ab0efacf60dfc6fa91692ce9d22e34f2147` |
| 3 | Environment is Production | PASS | Production |
| 4 | Visitor lists the catalog | PASS | 50 items |
| 5 | At least two items are available for the test | PASS | 50 available |
| 6 | Wrong password is refused | PASS | 401 invalid_credentials |
| 7 | student1 signs in | PASS |  |
| 8 | Session cookie attributes | PASS | celd.session: path=/; secure; samesite=strict; httponly |
| 9 | staff1 signs in | PASS |  |
| 10 | student2 signs in | PASS |  |
| 11 | Reserve LAP-001 | PASS | reservation ce089a04-10c8-46f7-8b0c-08dbaf625d65 |
| 12 | Second student cannot reserve the same item | PASS | 409 item_unavailable |
| 13 | Second student cannot read the first student's reservation | PASS | 404 |
| 14 | Student cannot record a pickup | PASS | 403 |
| 15 | POST without a CSRF token is refused (NFR-SEC-002) | PASS | 400 |
| 16 | Staff records pickup | PASS | CheckedOut |
| 17 | Staff records return | PASS | Returned |
| 18 | History has one event per change | PASS | Created -> PickedUp -> Returned |
| 19 | Item is available again after return | PASS |  |
| 20 | Reserve ACC-001 and keep it for the restart check | PASS | reservation d083ecb5-53af-4ed8-adf7-7dd470272d32 |

Saved student1's cookies and reservation ids to a temporary state file (local only, not committed).

All checks passed.

## 4. Restart: session continuity and persistent data

```text
$ docker compose restart app
 Container celd-prod-app-1 Started 
```
## Smoke: after restart

Target: http://localhost:8080  
Time (UTC): 2026-12-06T17:41:07.175Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `10637ab0efacf60dfc6fa91692ce9d22e34f2147`, expected `10637ab0efacf60dfc6fa91692ce9d22e34f2147` |
| 3 | Environment is Production | PASS | Production |
| 4 | Session from before the restart still works (no sign-in) | PASS | 200 Student One |
| 5 | Reservation made before the restart is still Reserved | PASS | d083ecb5-53af-4ed8-adf7-7dd470272d32 |
| 6 | Completed reservation still has its 3 history events | PASS | 3 events |
| 7 | CSRF-protected change works with the old session | PASS | Cancelled |

All checks passed.

## 5. Performance (AC-16, NFR-PERF-001)

### NFR-PERF-001 performance run

| Field | Value |
| --- | --- |
| Target | http://localhost:8080 |
| Running commit (/api/version) | `10637ab0efacf60dfc6fa91692ce9d22e34f2147` (Production) |
| Time (UTC) | 2026-12-06T17:41:07.944Z |
| Client machine | 13th Gen Intel(R) Core(TM) i7-13650HX, 20 logical cores, 63.8 GiB RAM, Windows_NT 10.0.26200, Node v24.14.0 |
| Dataset | 50 equipment items, 102 historical reservations (102 total) — required ≥ 50 / ≥ 100: **met** |
| Method | 1 warm-up (ignored) + 10 sequential timed requests per URL, signed in as staff1, time to last byte |

| Request | Min (ms) | Median (ms) | Slowest (ms) | Limit (ms) | Result |
| --- | --- | --- | --- | --- | --- |
| `GET /api/equipment?pageSize=100` | 3.7 | 4.5 | 5.0 | 2000 | PASS |
| `GET /api/equipment?search=item&category=Audio` | 3.9 | 4.3 | 5.0 | 2000 | PASS |
| `GET /api/staff/reservations` | 3.8 | 4.3 | 5.1 | 2000 | PASS |

**Overall: PASS**

## 6. Backup and restore drill

```text
Before backup:        Reservations=102 HistoryEvents=271 DataProtectionKeys=1
$ scripts/backup.sh  -> backups/celd-20261206T174108Z.dump (30808 bytes, pg_restore --list OK)
Simulated data loss:  Reservations=0 HistoryEvents=0
$ scripts/restore.sh backups/celd-20261206T174108Z.dump
After restore:        Reservations=102 HistoryEvents=271 DataProtectionKeys=1
Migrations recorded:  20261206172918_InitialCreate, 20261206172924_AddDataProtectionKeys
$ curl -s http://localhost:8080/healthz
Healthy
```
**Restore verified: every row count matches the backup.**

## Result

All sections passed. Finished (UTC) 2026-12-06T17:41:16Z.
