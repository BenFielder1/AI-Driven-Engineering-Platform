using Microsoft.AspNetCore.Builder;
using Microsoft.Net.Http.Headers;

namespace Tevrin.Hosting;

/// <summary>
/// FR-431, NFR-SEC: baseline response headers for a host that answers browsers directly (<c>nosniff</c>, no framing, no
/// referrer). Opt-in: <c>Tevrin.Api</c> sits behind the web server, which sets them (frontend <c>server.ts</c>), so it
/// doesn't call this and its responses are unchanged.
/// </summary>
public static class SecurityHeaders
{
    public const string ReferrerPolicy = "Referrer-Policy";

    /// <summary>Adds the headers to every response, unless the endpoint already set them.</summary>
    public static IApplicationBuilder UseTevrinSecurityHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.TryAdd(HeaderNames.XContentTypeOptions, "nosniff");
                headers.TryAdd(HeaderNames.XFrameOptions, "DENY");
                headers.TryAdd(ReferrerPolicy, "no-referrer");
                return Task.CompletedTask;
            });
            await next(context);
        });
    }
}
