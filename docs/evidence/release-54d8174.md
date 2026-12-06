# Release verification — `54d8174`

| Field | Value |
| --- | --- |
| Commit | `54d81740c3fd1397164cc854f16f26acf4bb8d11` |
| Started (UTC) | 2026-12-06T22:49:34Z |
| Host | MINGW64_NT-10.0-26200 3.6.6-1cdd4371.x86_64, Docker 29.9.2 |
| Stack | `docker-compose.prod.yml`: release image built from this commit + PostgreSQL 16 (persistent volume) |
| Script | `scripts/verify-release.sh` |

## 1. Build and deploy from a clean database

```text
$ docker image inspect celd:54d81740c3fd1397164cc854f16f26acf4bb8d11 --format '{{index .Config.Labels "org.opencontainers.image.revision"}}'
54d81740c3fd1397164cc854f16f26acf4bb8d11
$ curl -s http://localhost:8080/api/version
{"commit":"54d81740c3fd1397164cc854f16f26acf4bb8d11","environment":"Production","startedAtUtc":"2026-12-06T22:49:51.3054093Z"}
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
Build__Commit=54d81740c3fd1397164cc854f16f26acf4bb8d11
ConnectionStrings__Celd=Host=db;Port=5432;Database=celd;Username=celd;Password=*****
Seed__Enabled=true
Seed__PerformanceData=true
Seed__Users__0__Password=*****
Seed__Users__1__Password=*****
Seed__Users__2__Password=*****
$ curl -s -D - -o /dev/null http://localhost:8080/api/auth/csrf | grep -i set-cookie   # CSRF cookie; the session cookie's Secure flag is checked in section 3
$ curl -s http://localhost:8080/api/does-not-exist   # no stack traces, problem+json
{"type":"https://httpstatuses.io/404","title":"Not found.","status":404,"detail":"No such API endpoint.","category":"NotFound","errorCode":"not_found"}
```

## 3. Deployed reservation lifecycle

## Smoke: lifecycle

Target: http://localhost:8080  
Time (UTC): 2026-12-06T22:49:52.140Z

| # | Check | Result | Detail |
| --- | --- | --- | --- |
| 1 | GET /healthz (API and database reachable) | PASS | 200 Healthy |
| 2 | Running commit matches the release SHA | PASS | running `54d81740c3fd1397164cc854f16f26acf4bb8d11`, expected `54d81740c3fd1397164cc854f16f26acf4bb8d11` |
| 3 | Environment is Production | PASS | Production |
| 4 | Visitor lists the catalog | PASS | 50 items |
| 5 | At least four items are available for the test | PASS | 50 available |
| 6 | Wrong password is refused | **FAIL** | 500 server_error |
