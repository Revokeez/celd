using System.Text.Json.Serialization;
using Celd.Api.Application;
using Celd.Api.Auth;
using Celd.Api.Data;
using Celd.Api.Domain;
using Celd.Api.Http;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

// ---- Data Protection keys (ADR-004) ------------------------------------------------------------
// The keys encrypt the session and CSRF cookies. Kept in the database by default, so a restart or a
// redeploy does not sign everyone out, and every instance shares them. DataProtection:KeysPath can point
// them at a persistent disk instead.
// Chosen when the key ring is first needed, so every configuration source (including test hosts) applies.
builder.Services.AddDataProtection().SetApplicationName("CELD");
builder.Services.AddOptions<KeyManagementOptions>()
    .Configure<IServiceProvider, IConfiguration, ILoggerFactory>((options, services, config, loggers) =>
    {
        var keysPath = config["DataProtection:KeysPath"];
        options.XmlRepository = string.IsNullOrWhiteSpace(keysPath)
            ? new EntityFrameworkCoreXmlRepository<CeldDbContext>(services, loggers)
            : new FileSystemXmlRepository(new DirectoryInfo(keysPath), loggers);
    });

var cookieSecurity = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

// ---- Entity Framework Core + relational database -------------------------------------------
// The connection string is read lazily so tests and deployment can supply it through configuration.
// Any IInterceptor registered in DI is attached; production registers none (tests use this seam).
builder.Services.AddDbContext<CeldDbContext>((sp, options) =>
{
    var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Celd")
        ?? throw new InvalidOperationException("ConnectionStrings:Celd is not configured. See README, 'Configure secrets'.");
    options.UseNpgsql(connectionString);
    options.AddInterceptors(sp.GetServices<IInterceptor>());
});

// ---- Authentication & Authorization -----------------------------------------------------------
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserAccessor, HttpCurrentUserAccessor>();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<SessionCookieEvents>();

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "celd.session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = cookieSecurity;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.EventsType = typeof(SessionCookieEvents);
    });
builder.Services.AddAuthorization();

// CSRF cookie: HttpOnly and SameSite=Strict, stated explicitly. It is Secure whenever the request is HTTPS.
// SecurePolicy must NOT be Always: unlike the session cookie, antiforgery then throws on every request it
// sees as plain HTTP, which breaks sign-in behind a TLS-terminating proxy unless forwarded headers are on
// (IT-SEC-06). On Render, ForwardedHeaders__Enabled=true makes requests HTTPS, so the cookie is Secure.
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// Do not announce the web server software ("Server: Kestrel").
builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);

// ---- Central Application Service and domain services ----------------------------------------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<HistoryOperations>();
builder.Services.AddScoped<EquipmentService>();
builder.Services.AddScoped<ReservationService>();

// SRS v1.2 reservation rules (Day 7 R1/R2): cap, pickup window and cooldown, plus the expiry job.
builder.Services.Configure<ReservationPolicyOptions>(builder.Configuration.GetSection("Reservations"));
builder.Services.AddScoped<ReservationPolicy>();
builder.Services.AddHostedService<ReservationExpiryWorker>();
builder.Services.AddScoped<CentralApplicationService>();

// ---- API Controllers ---------------------------------------------------------------------------
// CSRF (NFR-SEC-002) is declared per controller with [AutoValidateAntiforgeryToken] (see ADR-003).
// Required: that attribute's filter is registered by MVC's view features, which AddControllers() omits.
builder.Services.AddMvcCore().AddViews();
builder.Services
    .AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .ConfigureApiBehaviorOptions(options =>
    {
        // Model validation failures use the same problem shape as every other error (FR-ERR-001).
        options.InvalidModelStateResponseFactory = context =>
        {
            var detail = string.Join(" ", context.ModelState
                .Where(e => e.Value?.Errors.Count > 0)
                .Select(e => $"{e.Key}: {e.Value!.Errors[0].ErrorMessage}"));
            return Problems.ToResult(OperationError.Validation("invalid_request", detail));
        };
    });

// Unhandled exceptions (for example a database failure) become a 500 problem with no internal details.
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
    {
        if (context.ProblemDetails.Status == StatusCodes.Status500InternalServerError)
        {
            context.ProblemDetails.Detail = "The operation did not complete. No changes were saved. Please refresh and try again.";
            context.ProblemDetails.Extensions["category"] = "ServerError";
            context.ProblemDetails.Extensions["errorCode"] = "server_error";
        }
    });

// ---- Operations: rate limits, health, build identity, reverse proxy -----------------------------
builder.Services.AddCeldRateLimits(builder.Configuration);
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");
builder.Services.AddSingleton(sp => BuildInfo.From(builder.Configuration, builder.Environment));

// Hosts such as Render end TLS at their proxy and forward plain HTTP. Trusting X-Forwarded-For/-Proto
// gives the real client IP (for rate limits) and scheme (for HTTPS redirection and HSTS).
// ForwardLimit = 1 reads only the entry the nearest proxy added, which a client cannot forge.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

// First, so every response carries the headers, including errors and static files (docs/security-headers.md).
// HSTS outside Development only: it would pin http://localhost to HTTPS in a developer's browser.
app.UseCeldSecurityHeaders(sendHsts: !app.Environment.IsDevelopment());

if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    app.UseForwardedHeaders();
}


app.UseExceptionHandler();

app.UseHttpsRedirection();

// The built React client (Dockerfile copies client/dist into wwwroot). Same origin as the API, so the
// SameSite=Strict cookies and the no-CORS design still hold in production.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();

app.MapHealthChecks("/healthz").DisableRateLimiting();
app.MapGet("/api/version", (BuildInfo build) => build).DisableRateLimiting();

// Unknown /api paths stay a problem+json 404; any other unknown path is a client route.
app.Map("/api/{**rest}", (HttpContext http) =>
    Problems.WriteAsync(http, OperationError.NotFound("not_found", "No such API endpoint.")));
app.MapFallbackToFile("index.html");

// ---- Database schema (EF Core migrations, ADR-004) and seed (SRS §2.3) --------------------------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CeldDbContext>();
    await DatabaseMigrator.MigrateAsync(db, scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Migrations"));

    if (app.Configuration.GetValue<bool>("Seed:Enabled"))
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Seed");
        await DbSeeder.SeedAsync(db, app.Configuration, logger);
    }
}

app.Run();

/// <summary>Exposed so the integration tests can host the API in memory.</summary>
public partial class Program;
