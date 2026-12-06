using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Celd.Api.Data;

/// <summary>
/// Brings the database schema up to date at startup with EF Core migrations (ADR-004).
///
/// Databases created before migrations existed (Week 2-3 used EnsureCreated, including the first
/// deployment) have the InitialCreate tables but no __EFMigrationsHistory table. Running migrations
/// on them would fail with "relation already exists", so they are baselined first: InitialCreate is
/// recorded as applied, and only the later migrations run.
/// </summary>
public static class DatabaseMigrator
{
    public const string InitialMigration = "20261206172918_InitialCreate";

    public static async Task MigrateAsync(CeldDbContext db, ILogger logger, CancellationToken ct = default)
    {
        if (await IsLegacyEnsureCreatedDatabaseAsync(db, ct))
        {
            logger.LogWarning(
                "Database was created without migrations. Baselining it at {Migration} before applying later migrations.",
                InitialMigration);

            var history = db.GetService<IHistoryRepository>();
            await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript(), ct);
            await db.Database.ExecuteSqlRawAsync(
                history.GetInsertScript(new HistoryRow(InitialMigration, ProductInfo.GetVersion())), ct);
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            logger.LogInformation("Applying {Count} migration(s): {Migrations}", pending.Count, string.Join(", ", pending));
        }

        await db.Database.MigrateAsync(ct);
    }

    /// <summary>True when the InitialCreate tables exist but EF has no record of any migration.</summary>
    private static async Task<bool> IsLegacyEnsureCreatedDatabaseAsync(CeldDbContext db, CancellationToken ct)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(ct);
        }

        try
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT to_regclass('public."__EFMigrationsHistory"') IS NULL
                   AND to_regclass('public."Reservations"') IS NOT NULL
                """,
                connection);
            return (bool)(await command.ExecuteScalarAsync(ct))!;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }
}
