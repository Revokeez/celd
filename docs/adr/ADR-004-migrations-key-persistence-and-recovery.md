# ADR-004: EF Core migrations, database-stored Data Protection keys, and tested recovery

**Status:** Accepted (Day 7, 2026-12-06). Replaces ADR-002 decision 4 ("EnsureCreated for now") and finding F6/F7.

## Context

Day 6 feedback and the Day 7 risk register (R4) found three gaps:

1. `EnsureCreatedAsync()` can create a schema but cannot change one. The first schema change after deployment would need the production database to be dropped.
2. Data Protection keys (they encrypt the session and CSRF cookies) were either kept in memory or, after commit `ab6b984`, in a container folder. Render's containers have no persistent disk by default, so every restart or redeploy made a new key ring and signed everyone out. Nobody had verified session continuity.
3. There was no backup or restore procedure, and no recovery had ever been tested.

## Decision

1. **Migrations.** The schema is defined by EF Core migrations in `server/Celd.Api/Data/Migrations/`. `InitialCreate` reproduces the existing EnsureCreated schema exactly. `AddDataProtectionKeys` is the first real schema change. At startup `DatabaseMigrator` applies pending migrations.
2. **Baseline for existing databases.** A database that has the InitialCreate tables but no `__EFMigrationsHistory` table (such as the first Render deployment) is *baselined*: InitialCreate is recorded as applied, then only the newer migrations run. Data is kept.
3. **Keys in PostgreSQL.** `CeldDbContext` implements `IDataProtectionKeyContext`. Keys are stored in the `DataProtectionKeys` table, so every restart, redeploy and instance shares them. `DataProtection:KeysPath` can still point keys at a persistent disk. The choice is made when keys are first needed, so every configuration source applies.
4. **Backups are part of the release.** `scripts/backup.sh` (pg_dump custom format, checked with `pg_restore --list`) and `scripts/restore.sh` are exercised by `scripts/verify-release.sh` on every CI run. See [recovery.md](../recovery.md).
5. **Migrations must stay compatible with the previous release** (expand, then contract): add columns and tables first, and remove old ones only one release later. Rolling back the app then never needs a schema rollback.

## Consequences

- (+) Schema changes can be deployed without losing data. A legacy database upgrades in place (test IT-OPS-04).
- (+) Users stay signed in across restarts (IT-OPS-01, and section 4 of every release report). The negative control IT-OPS-02 shows the sign-out that happens without it.
- (+) Backup and restore are tested, not just described: row counts are compared after a simulated data loss.
- (−) Migrations run at application startup. Two instances starting together would race on the migration lock (EF Core 9+ takes a database lock, so one waits). With more instances, run migrations as a separate deploy step instead.
- (−) The keys sit in the same database as the data they protect. A database backup therefore contains the keys. Backups must be protected like the database itself.
- (−) The migrations are PostgreSQL-specific. Unit tests on SQLite still build their schema with `EnsureCreated`.
- (−) A new migration is now a required step whenever the model changes. IT-OPS-03 fails CI if someone forgets (`HasPendingModelChanges`).

## How to add a schema change

```bash
dotnet ef migrations add <Name> --project server/Celd.Api --output-dir Data/Migrations
dotnet test tests/Celd.Tests     # IT-OPS-03 confirms model and migrations agree
dotnet ef migrations script --idempotent --project server/Celd.Api   # review the SQL before release
```
