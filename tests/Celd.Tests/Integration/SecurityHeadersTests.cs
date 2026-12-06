using System.Net;
using Celd.Api.Http;
using Celd.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Npgsql;

namespace Celd.Tests.Integration;

/// <summary>
/// Browser security headers (docs/security-headers.md), checked against the findings of the MDN HTTP
/// Observatory scan: CSP, HSTS, X-Content-Type-Options, X-Frame-Options, Referrer-Policy and the
/// Cross-Origin-* policies. Every kind of response must carry them, including errors.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class SecurityHeadersTests(PostgresFixture postgres) : IntegrationTestBase(postgres)
{
    private static readonly Dictionary<string, string> Expected = new()
    {
        ["Content-Security-Policy"] = SecurityHeaders.ContentSecurityPolicy,
        ["Strict-Transport-Security"] = "max-age=63072000; includeSubDomains",
        ["X-Content-Type-Options"] = "nosniff",
        ["X-Frame-Options"] = "DENY",
        ["Referrer-Policy"] = "no-referrer",
        ["Cross-Origin-Opener-Policy"] = "same-origin",
        ["Cross-Origin-Embedder-Policy"] = "require-corp",
        ["Cross-Origin-Resource-Policy"] = "same-origin",
        ["Permissions-Policy"] = SecurityHeaders.PermissionsPolicy,
        ["X-Permitted-Cross-Domain-Policies"] = "none",
    };

    [Fact] // IT-SEC-01 — success, client page, not found, unauthenticated and CSRF-rejected responses
    public async Task Every_kind_of_response_carries_the_security_headers()
    {
        var visitor = NewClient();
        var responses = new Dictionary<string, HttpResponseMessage>
        {
            ["GET /api/equipment"] = await visitor.GetAsync("/api/equipment"),
            ["GET /healthz"] = await visitor.GetAsync("/healthz"),
            ["GET / (client)"] = await visitor.GetAsync("/"),
            ["GET /api/no-such-endpoint (404)"] = await visitor.GetAsync("/api/no-such-endpoint"),
            ["GET /api/reservations/mine (401)"] = await visitor.GetAsync("/api/reservations/mine"),
            ["POST without CSRF token (400)"] = await visitor.PostAsync("/api/auth/login", new { userName = "x", password = "y" }, withCsrf: false),
        };

        foreach (var (name, response) in responses)
        {
            AssertSecurityHeaders(name, response);
        }

        Assert.Equal(HttpStatusCode.NotFound, responses["GET /api/no-such-endpoint (404)"].StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, responses["GET /api/reservations/mine (401)"].StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, responses["POST without CSRF token (400)"].StatusCode);
    }

    [Fact] // IT-SEC-02 — the exception handler clears the response; the headers must survive it
    public async Task Server_error_response_still_carries_the_security_headers()
    {
        var student = await SignedInAsync(TestUsers.Student1);
        var itemId = await ItemIdAsync("CAM-002");

        await ExecuteSqlAsync("""
            CREATE OR REPLACE FUNCTION celd_test_fail_history() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'forced history failure (test)'; END; $$ LANGUAGE plpgsql;
            CREATE TRIGGER celd_test_fail_history BEFORE INSERT ON "HistoryEvents"
            FOR EACH ROW EXECUTE FUNCTION celd_test_fail_history();
            """);
        var response = await student.PostAsync("/api/reservations", new { equipmentItemId = itemId });
        await ExecuteSqlAsync("""DROP TRIGGER IF EXISTS celd_test_fail_history ON "HistoryEvents";""");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        AssertSecurityHeaders("POST /api/reservations (500)", response);
    }

    [Fact] // IT-SEC-03 — per-user API data is never stored by browsers or shared caches
    public async Task Api_responses_are_not_cacheable_and_do_not_name_the_server()
    {
        var student = await SignedInAsync(TestUsers.Student1);
        var response = await student.GetAsync("/api/reservations/mine");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore, "Cache-Control: no-store expected on API responses");
        Assert.False(response.Headers.Contains("Server"), "The Server header must not be sent");
    }

    [Fact] // IT-SEC-04 — the CSRF cookie has the same protection as the session cookie
    public async Task Csrf_cookie_is_HttpOnly_Secure_and_SameSite_Strict()
    {
        var raw = Factory.CreateDefaultClient(BaseUri); // no cookie jar, so the raw Set-Cookie is visible
        var response = await raw.GetAsync("/api/auth/csrf");

        var cookie = response.Headers.GetValues("Set-Cookie")
            .First(c => c.StartsWith(".AspNetCore.Antiforgery.")).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
    }

    [Fact] // IT-SEC-06 — regression: behind a TLS-terminating proxy the app may see plain HTTP; sign-in must still work
    public async Task Csrf_token_and_sign_in_work_when_the_app_sees_plain_http()
    {
        var http = new ApiClient(Factory.CreateDefaultClient(new Uri("http://localhost"), new CookieContainerHandler(new CookieContainer())));

        var csrf = await http.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        var login = await http.LoginAsync(TestUsers.Student1, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact] // IT-SEC-05 — negative control: no HSTS in Development, so http://localhost is not pinned to HTTPS
    public async Task Development_sends_the_other_headers_but_not_HSTS()
    {
        await using var development = Factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        var response = await development.CreateDefaultClient(BaseUri).GetAsync("/api/equipment");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
        Assert.Equal(SecurityHeaders.ContentSecurityPolicy, Single(response, "Content-Security-Policy"));
    }

    private static void AssertSecurityHeaders(string name, HttpResponseMessage response)
    {
        foreach (var (header, value) in Expected)
        {
            Assert.True(Single(response, header) == value,
                $"{name}: expected {header}: {value}, got {Single(response, header) ?? "(missing)"}");
        }
    }

    private static string? Single(HttpResponseMessage response, string header) =>
        response.Headers.TryGetValues(header, out var values) || response.Content.Headers.TryGetValues(header, out values)
            ? string.Join(", ", values)
            : null;

    private async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
