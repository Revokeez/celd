# Clean-checkout reproducibility run — `23da48e`

| Field | Value |
| --- | --- |
| Commit | `23da48ec844afcda4919046d05c9ec20e9b6f38b` |
| Date (UTC) | 2026-12-06T22:56:29Z |
| Machine | MINGW64_NT-10.0-26200 3.6.6-1cdd4371.x86_64 |
| Empty folder | new temporary directory (mktemp -d) |
| Script | `scripts/clean-checkout.sh` (follows README sections 1-6) |

### 1. Clone into an empty folder and check out the commit

```text
$ git clone --quiet --no-local /c/COMP3402/celd /tmp/tmp.Q879cOyQUV/celd
$ git checkout --quiet 23da48ec844afcda4919046d05c9ec20e9b6f38b
$ git log -1 --format=%H %s
23da48ec844afcda4919046d05c9ec20e9b6f38b Merge teammate's README/appsettings update (02abeed); seed in Development only
$ ls -A
docker-compose.prod.yml
docker-compose.yml
docs
scripts
server
tests
```

### 2. Prerequisites (README section 1)

```text
$ dotnet --version
10.0.402
$ node --version
v24.14.0
$ docker version --format Docker {{.Server.Version}}
Docker 29.9.2
```

### 3. Configure (README sections 2-3) and start the database

```text
$ cp .env.example .env   (values replaced with random ones; not shown)
$ docker compose up -d --wait
 Container celd-clean-23da48e-1139-db-1 Creating 
 Container celd-clean-23da48e-1139-db-1 Created 
 Container celd-clean-23da48e-1139-db-1 Starting 
 Container celd-clean-23da48e-1139-db-1 Started 
 Container celd-clean-23da48e-1139-db-1 Waiting 
 Container celd-clean-23da48e-1139-db-1 Healthy 
(Compose project celd-clean-23da48e-1139, database on port 55432)
```

### 4. Restore with lock files and build (README section 4)

```text
$ dotnet restore tests/Celd.Tests --locked-mode
  Determining projects to restore...
  Restored <clean-clone>\celd\tests\Celd.Tests\Celd.Tests.csproj (in 265 ms).
  Restored <clean-clone>\celd\server\Celd.Api\Celd.Api.csproj (in 265 ms).
$ dotnet build tests/Celd.Tests --no-restore -c Release
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:01.52
```

### 5. Full test suite: unit + integration on real PostgreSQL (README section 6)

```text
$ dotnet test tests/Celd.Tests --no-build -c Release
Test run for <clean-clone>\celd\tests\Celd.Tests\bin\Release\net10.0\Celd.Tests.dll (.NETCoreApp,Version=v10.0)
A total of 1 test files matched the specified pattern.
Passed!  - Failed:     0, Passed:   120, Skipped:     0, Total:   120, Duration: 21 s - Celd.Tests.dll (net10.0)
```

### 6. Client: locked install, type check, production build (README section 4)

```text
$ npm --prefix client ci
  run `npm fund` for details
found 0 vulnerabilities
$ npm --prefix client run build
[2mdist/[22m[32mindex.html                 [39m[1m[2m  0.43 kB[22m[1m[22m[2m │ gzip:  0.29 kB[22m
[2mdist/[22m[35massets/index-UzaV9U35.css  [39m[1m[2m  9.43 kB[22m[1m[22m[2m │ gzip:  2.69 kB[22m
[2mdist/[22m[36massets/index-JlJ8ArfV.js   [39m[1m[2m210.62 kB[22m[1m[22m[2m │ gzip: 65.74 kB[22m
[32m✓ built in 542ms[39m
```

### 7. Start the API from the clean checkout and use it

```text
      Applying 3 migration(s): 20261206172918_InitialCreate, 20261206172924_AddDataProtectionKeys, 20261206180504_SystemActorForExpiry
      Applying migration '20261206172918_InitialCreate'.
      Applying migration '20261206172924_AddDataProtectionKeys'.
      Applying migration '20261206180504_SystemActorForExpiry'.
      Seeded 7 equipment items.
      Seeded Student account student1.
      Seeded Student account student2.
      Seeded Staff account staff1.
      Now listening on: http://localhost:5080
```

### 8. Smoke: lifecycle

Target: http://localhost:5080  
Time (UTC): 2026-12-06T22:57:13.850Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `23da48ec844afcda4919046d05c9ec20e9b6f38b`, expected `23da48ec844afcda4919046d05c9ec20e9b6f38b` |
| 3 | Environment is Development | PASS | Development |
| 4 | Visitor lists the catalog | PASS | 7 items |
| 5 | At least four items are available for the test | PASS | 7 available |
| 6 | Wrong password is refused | PASS | 401 invalid_credentials |
| 7 | student1 signs in | PASS |  |
| 8 | Session cookie attributes | PASS | celd.session: path=/; samesite=strict; httponly |
| 9 | staff1 signs in | PASS |  |
| 10 | student2 signs in | PASS |  |
| 11 | Reserve LAP-001 | PASS | reservation 43ff7f60-2c42-4e45-888e-90c04d727126 |
| 12 | Second student cannot reserve the same item | PASS | 409 item_unavailable |
| 13 | Second student cannot read the first student's reservation | PASS | 404 |
| 14 | Student cannot record a pickup | PASS | 403 |
| 15 | POST without a CSRF token is refused (NFR-SEC-002) | PASS | 400 |
| 16 | Staff records pickup | PASS | CheckedOut |
| 17 | Staff records return | PASS | Returned |
| 18 | History has one event per change | PASS | Created -> PickedUp -> Returned |
| 19 | Item is available again after return | PASS |  |
| 20 | Reserve ACC-001 and keep it for the restart check | PASS | reservation 3ca2e3f6-ad3b-4c72-9a50-1ce86017adc0 |
| 21 | Reserved reservation shows its pickup deadline (BR-RES-010) | PASS | 2026-12-08T22:57:14.505923Z |
| 22 | Second active reservation (CAM-002) is allowed | PASS |  |
| 23 | Third active reservation is refused (BR-RES-009, cap 2) | PASS | 409 reservation_limit_reached |
| 24 | Cancel CAM-002 | PASS |  |
| 25 | Re-reserving a just-cancelled item waits (BR-RES-011) | PASS | 409 cooldown_active |
| 26 | Security headers on GET / | PASS | 7 headers correct (status 404) |
| 27 | Security headers on GET /api/no-such-endpoint | PASS | 7 headers correct (status 404) |
| 28 | API responses are not cacheable and do not name the app server | PASS | cache-control: no-store; server: (none) |

Saved student1's cookies and reservation ids to a local state file for the after-restart check (not committed).

All checks passed.

## Result

Every step above ran in a fresh clone with no files from the developer working copy. **Reproducible: yes.**
