# Backup, restore and recovery

Covers Day 7 risk R4 and ADR-004. Every procedure here has been executed; see "Tested" under each one.

## 1. Back up

**Local / production-like stack:**

```bash
scripts/backup.sh                         # -> backups/celd-<UTC>.dump (custom format, git-ignored)
```

The script fails if `pg_restore --list` cannot read the dump, so an unreadable backup is never reported as a success.

**Hosted database (Render):** use the database's *external* connection URL from the dashboard. Use pg_dump 16 or newer, or run it in a container:

```bash
docker run --rm -e PGURL="<external connection URL>" postgres:16-alpine \
  sh -c 'pg_dump "$PGURL" -Fc --no-owner' > backups/celd-render-$(date -u +%Y%m%dT%H%M%SZ).dump
```

**When:** before every deploy that contains a migration, and at least weekly. Free Render databases have no automatic backups.
**Protect backups like the database:** they contain password hashes and the Data Protection keys (ADR-004).

*Tested:* every run of `scripts/verify-release.sh`. Latest: [release-d6cb908.md](evidence/release-d6cb908.md) §6.

## 2. Restore

**Local / production-like stack** (destructive: replaces current data):

```bash
scripts/restore.sh backups/celd-<UTC>.dump
```

This stops the app (no writes during the restore), drops and recreates the database, runs `pg_restore --exit-on-error`, and starts the app. On start the app applies any newer migrations, so a dump from an older release is upgraded in place.

**Hosted:** stop the Render service (Suspend), then:

```bash
docker run --rm -i -e PGURL="<external connection URL>" postgres:16-alpine \
  sh -c 'pg_restore --clean --if-exists --no-owner --exit-on-error -d "$PGURL"' < backups/celd-render-<UTC>.dump
```

Then resume the service and run the smoke check ([deployment.md](deployment.md) §3).

*Tested (drill):* [release-d6cb908.md](evidence/release-d6cb908.md) §6. Steps: back up (103 reservations, 273 history events, 1 key), delete every row in every table to simulate data loss, restore, then compare. All counts matched, all three migrations were recorded, and `/healthz` returned Healthy. Because the keys are restored too, sessions from before the backup still work.

## 3. Roll back a bad release

1. **Render:** service → Events → choose the last good deploy → **Rollback**. The previous image comes back within about a minute.
2. Confirm with `/api/version`, which must show the previous SHA, and then the smoke check.
3. Fix forward on `main`. CI must be green before the next deploy (Auto-Deploy "After CI Checks Pass").

**Why rollback needs no database step:** migrations follow expand/contract (ADR-004). A release only *adds* tables and columns, and the removal of old ones waits a full release. The previous image therefore runs on the newer schema. Restore from backup (§2) only if a release corrupted data.

**Exception: rolling back to a release older than `d22442b`.** Once any reservation has expired, the database holds rows that older code cannot read: status `Expired`, and history events with no actor. Older releases fail on the reservation and history pages. To go back past `d22442b`:
1. Roll back only to `d22442b` or newer if at all possible. To switch the new rules off without code, set `Reservations__MaxActivePerStudent=1000`, `Reservations__CancelCooldownMinutes=0` and `Reservations__PickupWindowHours=100000`, then restart.
2. Otherwise restore a backup taken **before** `d22442b` was deployed (§2). Changes made since that backup are lost.

*Tested:* the old-code-on-new-schema property is covered by IT-OPS-04, where a database at the previous schema upgrades and keeps working. The Render Rollback button itself has not been exercised yet. Do it once at the next deploy and record the result here.

## 4. Failed migration at startup

The app logs the error and exits. Render keeps the previous deploy serving traffic, because the health check never passes.

1. Read the log line from `Microsoft.EntityFrameworkCore.Migrations`.
2. PostgreSQL runs each migration in a transaction, so a failed migration leaves the schema as it was.
3. Fix the migration and push. CI's IT-OPS-03 and IT-OPS-04 must pass before deploy.

## 5. Lost or rotated Data Protection keys

Losing the keys only signs everyone out. No data is lost: they sign in again. To rotate the keys on purpose, for example after a backup leak, delete the rows in `DataProtectionKeys` and restart. A new key ring is created.
