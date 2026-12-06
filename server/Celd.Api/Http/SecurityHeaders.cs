namespace Celd.Api.Http;

/// <summary>
/// Browser security headers on every response: the React client, the API, health checks, and error
/// responses. Each header is set when the response starts, so the exception handler cannot remove it
/// when it clears the response. See docs/security-headers.md.
/// </summary>
public static class SecurityHeaders
{
    // The client is one bundled script and one stylesheet, served from this origin, with no inline code
    // and no third-party content. So the policy allows only this origin and blocks everything else,
    // including being framed (frame-ancestors replaces X-Frame-Options in modern browsers).
    public const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; " +
        "connect-src 'self'; manifest-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    // Two years, every subdomain. Browsers ignore HSTS on plain-HTTP responses (RFC 6797 §8.1), so sending
    // it on every response is safe. It also does not depend on the proxy reporting the scheme, which is
    // why the built-in UseHsts() (HTTPS requests only) sent nothing behind Render's proxy.
    public const string StrictTransportSecurity = "max-age=63072000; includeSubDomains";

    // The app uses none of these browser features.
    public const string PermissionsPolicy =
        "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()";

    public static IApplicationBuilder UseCeldSecurityHeaders(this IApplicationBuilder app, bool sendHsts) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Embedder-Policy"] = "require-corp";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                headers["Permissions-Policy"] = PermissionsPolicy;
                headers["X-Permitted-Cross-Domain-Policies"] = "none";
                if (sendHsts)
                {
                    headers.StrictTransportSecurity = StrictTransportSecurity;
                }

                // API answers are per-user (reservations, the session) and must not be kept by browsers or
                // shared caches. The client's bundled files keep their normal caching.
                if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/healthz"))
                {
                    headers.CacheControl = "no-store";
                }

                return Task.CompletedTask;
            });
            return next(context);
        });
}
