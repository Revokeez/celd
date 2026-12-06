# Clean-checkout reproducibility run — `d6cb908`

| Field | Value |
| --- | --- |
| Commit | `d6cb908f5397705cb10e82c7b662b9035e82960d` |
| Date (UTC) | 2026-12-06T18:29:42Z |
| Machine | MINGW64_NT-10.0-26200 3.6.6-1cdd4371.x86_64 |
| Empty folder | new temporary directory (mktemp -d) |
| Script | `scripts/clean-checkout.sh` (follows README sections 1-6) |

### 1. Clone into an empty folder and check out the commit

```text
$ git clone --quiet --no-local /c/COMP3402/celd /tmp/tmp.Nxds0Xgtnv/celd
$ git checkout --quiet d6cb908f5397705cb10e82c7b662b9035e82960d
$ git log -1 --format=%H %s
d6cb908f5397705cb10e82c7b662b9035e82960d Fix known-vulnerable dependencies; redact paths in clean-checkout report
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
 Container celd-clean-d6cb908-901-db-1 Creating 
 Container celd-clean-d6cb908-901-db-1 Created 
 Container celd-clean-d6cb908-901-db-1 Starting 
 Container celd-clean-d6cb908-901-db-1 Started 
 Container celd-clean-d6cb908-901-db-1 Waiting 
 Container celd-clean-d6cb908-901-db-1 Healthy 
(Compose project celd-clean-d6cb908-901, database on port 55432)
```

### 4. Restore with lock files and build (README section 4)

```text
$ dotnet restore tests/Celd.Tests --locked-mode
  Determining projects to restore...
  Restored <clean-clone>\celd\tests\Celd.Tests\Celd.Tests.csproj (in 1.04 sec).
  Restored <clean-clone>\celd\server\Celd.Api\Celd.Api.csproj (in 1.04 sec).
$ dotnet build tests/Celd.Tests --no-restore -c Release
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:01.57
```

### 5. Full test suite: unit + integration on real PostgreSQL (README section 6)

```text
$ dotnet test tests/Celd.Tests --no-build -c Release
Test run for <clean-clone>\celd\tests\Celd.Tests\bin\Release\net10.0\Celd.Tests.dll (.NETCoreApp,Version=v10.0)
A total of 1 test files matched the specified pattern.
Passed!  - Failed:     0, Passed:   114, Skipped:     0, Total:   114, Duration: 22 s - Celd.Tests.dll (net10.0)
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
[32m✓ built in 658ms[39m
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
Time (UTC): 2026-12-06T18:30:31.988Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `d6cb908f5397705cb10e82c7b662b9035e82960d`, expected `d6cb908f5397705cb10e82c7b662b9035e82960d` |
| 3 | Environment is Development | PASS | Development |
| 4 | Visitor lists the catalog | PASS | 7 items |
| 5 | At least four items are available for the test | PASS | 7 available |
| 6 | Wrong password is refused | PASS | 401 invalid_credentials |
| 7 | student1 signs in | PASS |  |
| 8 | Session cookie attributes | PASS | celd.session: path=/; samesite=strict; httponly |
| 9 | staff1 signs in | PASS |  |
| 10 | student2 signs in | PASS |  |
| 11 | Reserve LAP-001 | PASS | reservation c3a1b8c6-e320-46dd-becd-fa0be12ca8f7 |
| 12 | Second student cannot reserve the same item | PASS | 409 item_unavailable |
| 13 | Second student cannot read the first student's reservation | PASS | 404 |
| 14 | Student cannot record a pickup | PASS | 403 |
| 15 | POST without a CSRF token is refused (NFR-SEC-002) | PASS | 400 |
| 16 | Staff records pickup | PASS | CheckedOut |
| 17 | Staff records return | PASS | Returned |
| 18 | History has one event per change | PASS | Created -> PickedUp -> Returned |
| 19 | Item is available again after return | PASS |  |
| 20 | Reserve ACC-001 and keep it for the restart check | PASS | reservation 13073a00-7bd3-41e0-a601-249a2504fc64 |
| 21 | Reserved reservation shows its pickup deadline (BR-RES-010) | PASS | 2026-12-08T18:30:32.752169Z |
| 22 | Second active reservation (CAM-002) is allowed | PASS |  |
| 23 | Third active reservation is refused (BR-RES-009, cap 2) | PASS | 409 reservation_limit_reached |
| 24 | Cancel CAM-002 | PASS |  |
| 25 | Re-reserving a just-cancelled item waits (BR-RES-011) | PASS | 409 cooldown_active |

Saved student1's cookies and reservation ids to a local state file for the after-restart check (not committed).

All checks passed.

## Result

Every step above ran in a fresh clone with no files from the developer working copy. **Reproducible: yes.**
