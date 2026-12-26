using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace TrainingProject.Web.Common.Middleware;

public static class SecurityHeadersMiddleware
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            // X-XSS-Protection is deprecated; modern browsers ignore it, and
            // older ones (IE, legacy Edge) had XSS filters that could be
            // abused as XS-Leak side channels. OWASP + MDN both recommend
            // either omitting the header or setting it to 0. CSP below is
            // the real defence.
            context.Response.Headers["X-XSS-Protection"] = "0";
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            context.Response.Headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=()";
            context.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; " +
                "script-src 'self' https://cdn.jsdelivr.net; " +
                "style-src 'self' https://cdn.jsdelivr.net; " +
                "font-src 'self' https://cdn.jsdelivr.net; " +
                "img-src 'self' data:; " +
                // base-uri 'self' blocks a <base href> injection from
                // redirecting relative script-src loads to an attacker host.
                // object-src 'none' kills legacy plugin vectors (Flash,
                // applets) which default-src 'self' would otherwise allow.
                "base-uri 'self'; " +
                "object-src 'none'; " +
                "frame-ancestors 'none';";
            await next();
        });
    }
}
