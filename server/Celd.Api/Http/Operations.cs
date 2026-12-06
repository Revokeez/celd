using System.Threading.RateLimiting;
using Celd.Api.Application;
using Celd.Api.Data;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Celd.Api.Http;

/// <summary>
/// Which build is running (AC-15). The commit comes from the Build:Commit setting (the Dockerfile sets it
/// from the GIT_SHA build argument) or, on Render, the RENDER_GIT_COMMIT variable the platform injects.
/// </summary>
public sealed record BuildInfo(string Commit, string Environment, DateTime StartedAtUtc)
{
    public static BuildInfo From(IConfiguration config, IHostEnvironment env) => new(
        FirstNonEmpty(config["Build:Commit"], config["RENDER_GIT_COMMIT"]) ?? "unknown",
        env.EnvironmentName,
        DateTime.UtcNow);

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v) && v != "unknown");
}

/// <summary>Readiness: the API can reach its database. Used by the deployment smoke check and the host.</summary>
public sealed class DatabaseHealthCheck(CeldDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Database unreachable.");
}

/// <summary>
/// Day 7 risk R3, authentication abuse and excessive API requests (docs/day7-risk-register.md).
/// Two fixed-window limits, both partitioned by client IP and set in configuration:
///   - "login": strict, applied to POST /api/auth/login only (password guessing).
///   - global: generous, applied to every /api request (scripted flooding).
/// Rejections are the standard problem shape with status 429 and errorCode "rate_limited".
/// </summary>
public static class RateLimits
{
    public const string LoginPolicy = "login";

    public static IServiceCollection AddCeldRateLimits(this IServiceCollection services, IConfiguration config)
    {
        var login = config.GetSection("RateLimiting:Login");
        var api = config.GetSection("RateLimiting:Api");

        return services.AddRateLimiter(options =>
        {
            options.OnRejected = (context, _) => new ValueTask(Problems.WriteAsync(context.HttpContext, OperationError.RateLimited()));

            options.AddPolicy(LoginPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientKey(http), _ => Window(login, permitLimit: 10, seconds: 60)));

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
                http.Request.Path.StartsWithSegments("/api")
                    ? RateLimitPartition.GetFixedWindowLimiter(ClientKey(http), _ => Window(api, permitLimit: 300, seconds: 60))
                    : RateLimitPartition.GetNoLimiter("not-api"));
        });
    }

    // Behind a proxy this is the real client address only because UseForwardedHeaders runs first.
    private static string ClientKey(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static FixedWindowRateLimiterOptions Window(IConfigurationSection section, int permitLimit, int seconds) => new()
    {
        PermitLimit = section.GetValue("PermitLimit", permitLimit),
        Window = TimeSpan.FromSeconds(section.GetValue("WindowSeconds", seconds)),
        QueueLimit = 0,
    };
}
