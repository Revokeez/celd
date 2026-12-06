using System.Net;
using System.Net.Http.Json;
using Celd.Api.Application;
using Celd.Api.Data;
using Celd.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Celd.Tests.Integration;

/// <summary>
/// Day 6 feedback, "demonstrate observable results for each hardening measure". Each hardening measure
/// has a test that observes its effect, and where possible a negative control showing the failure
/// it prevents. All run against real PostgreSQL.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class ProductionReadinessTests(PostgresFixture postgres) : IntegrationTestBase(postgres)
{
    private readonly PostgresFixture _postgres = postgres;

    // ---------------- Session continuity across restarts (ADR-004) ----------------

    [Fact] // IT-OPS-01 — NFR-REL-002, FR-AUT-002: a restart or redeploy does not sign users out
    public async Task Signed_in_session_survives_an_application_restart()
    {
        var cookies = new CookieContainer(); // one browser, kept across the restart
        var before = NewClient(cookies);
        Assert.Equal(HttpStatusCode.OK, (await before.LoginAsync(TestUsers.Student1, TestUsers.Password)).StatusCode);
        var reservation = await ReserveOkAsync(before, await ItemIdAsync("CAM-001"));

        await RestartAsync();

        var after = NewClient(cookies);
        var me = await after.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal("Student One", (await me.Content.ReadFromJsonAsync<CurrentUserDto>())!.DisplayName);

        // The same browser can still make CSRF-protected changes without signing in again.
        var cancel = await after.PostAsync($"/api/reservations/{reservation.Id}/cancel");
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        await using var db = NewDb();
        Assert.True(await db.DataProtectionKeys.AnyAsync(), "Keys should be stored in the database.");
    }

    [Fact] // IT-OPS-02 — negative control for IT-OPS-01: without shared keys, the old cookie is rejected
    public async Task Without_persisted_keys_a_restart_signs_everyone_out()
    {
        await RestartAsync(new() { ["DataProtection:KeysPath"] = NewTempDirectory() });
        var cookies = new CookieContainer();
        Assert.Equal(HttpStatusCode.OK, (await NewClient(cookies).LoginAsync(TestUsers.Student1, TestUsers.Password)).StatusCode);

        // A different key ring, as on a host with no persistent storage.
        await RestartAsync(new() { ["DataProtection:KeysPath"] = NewTempDirectory() });

        Assert.Equal(HttpStatusCode.Unauthorized, (await NewClient(cookies).GetAsync("/api/auth/me")).StatusCode);
    }

    // ---------------- EF Core migrations (ADR-004) ----------------

    [Fact] // IT-OPS-03 — schema comes from migrations, all applied, and they match the model
    public async Task Schema_is_built_by_migrations_and_matches_the_model()
    {
        await using var db = NewDb();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
        Assert.Equal(db.Database.GetMigrations(), applied);
        Assert.Contains(DatabaseMigrator.InitialMigration, applied);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges(), "The model changed without a migration. Run dotnet ef migrations add.");
    }

    [Fact] // IT-OPS-04 — a database created by EnsureCreated (the first deployment) upgrades in place, keeping its data
    public async Task Legacy_database_without_migration_history_is_baselined_and_upgraded()
    {
        var legacy = await _postgres.CreateDatabaseAsync();
        var options = new DbContextOptionsBuilder<CeldDbContext>().UseNpgsql(legacy).Options;

        // Recreate the pre-migration state: InitialCreate's tables, existing data, no history table.
        await using (var db = new CeldDbContext(options))
        {
            await db.GetService<IMigrator>().MigrateAsync(DatabaseMigrator.InitialMigration);
            await db.Database.ExecuteSqlRawAsync("""DROP TABLE "__EFMigrationsHistory" """);
            await db.Database.ExecuteSqlRawAsync(
                """INSERT INTO "EquipmentItems" ("Id","AssetCode","Name","Category","Description") VALUES (gen_random_uuid(),'OLD-001','Pre-existing item','Legacy','Created before migrations')""");
        }

        await using (var factory = new CeldApiFactory(legacy))
        {
            _ = factory.Server; // starts the app: baseline + remaining migrations + seed
        }

        await using (var db = new CeldDbContext(options))
        {
            Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
            Assert.True(await db.EquipmentItems.AnyAsync(i => i.AssetCode == "OLD-001"), "Existing data must survive the upgrade.");
            _ = await db.DataProtectionKeys.CountAsync(); // throws if the later migration's table was not created
        }
    }

    // ---------------- Rate limiting (Day 7 R3) ----------------

    [Fact] // IT-OPS-05 — repeated sign-in attempts from one client are throttled with 429
    public async Task Repeated_sign_in_attempts_are_throttled()
    {
        await RestartAsync(new() { ["RateLimiting:Login:PermitLimit"] = "3" });
        var attacker = NewClient();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await attacker.LoginAsync(TestUsers.Student1, "guess-" + i)).StatusCode);
        }

        var blocked = await attacker.LoginAsync(TestUsers.Student1, TestUsers.Password); // even the right password
        Assert.Equal("rate_limited", await AssertProblemAsync(blocked, HttpStatusCode.TooManyRequests, "RateLimited"));

        // Browsing is not affected by the sign-in limit.
        Assert.Equal(HttpStatusCode.OK, (await attacker.GetAsync("/api/equipment")).StatusCode);
    }

    [Fact] // IT-OPS-06 — a client flooding the API is throttled; the health check is exempt
    public async Task Excessive_api_requests_are_throttled_but_health_check_is_not()
    {
        await RestartAsync(new() { ["RateLimiting:Api:PermitLimit"] = "5" });
        var client = NewClient();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/equipment")).StatusCode);
        }

        Assert.Equal("rate_limited", await AssertProblemAsync(await client.GetAsync("/api/equipment"), HttpStatusCode.TooManyRequests, "RateLimited"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz")).StatusCode);
    }

    // ---------------- Health, release identity, error shape ----------------

    [Fact] // IT-OPS-07 — AC-15: the running build reports its commit; readiness checks the database
    public async Task Health_and_version_endpoints_identify_the_running_release()
    {
        await RestartAsync(new() { ["Build:Commit"] = "0123abc" });
        var client = NewClient();

        var health = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());

        var version = (await client.Http.GetFromJsonAsync<VersionDto>("/api/version"))!;
        Assert.Equal("0123abc", version.Commit);
        Assert.Equal("Testing", version.Environment);
    }

    [Fact] // IT-OPS-08 — FR-ERR-001: unknown API paths are problem+json 404s, not the client's HTML page
    public async Task Unknown_api_path_is_a_problem_not_the_client_page()
    {
        var code = await AssertProblemAsync(await NewClient().GetAsync("/api/does-not-exist"), HttpStatusCode.NotFound, "NotFound");
        Assert.Equal("not_found", code);
    }

    private sealed record VersionDto(string Commit, string Environment, DateTime StartedAtUtc);

    private async Task RestartAsync(Dictionary<string, string?>? overrides = null)
    {
        await Factory.DisposeAsync();
        Factory = new CeldApiFactory(ConnectionString, overrides);
        _ = Factory.Server;
    }

    private static string NewTempDirectory() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "celd-keys-" + Guid.NewGuid().ToString("N"))).FullName;
}
