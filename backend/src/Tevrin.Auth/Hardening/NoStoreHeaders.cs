using Microsoft.Net.Http.Headers;

namespace Tevrin.Auth.Hardening;

/// <summary>FR-477: every response of the auth host carries <c>Cache-Control: no-store</c> (and <c>Pragma: no-cache</c>
/// for HTTP/1.0 caches), whatever the endpoint set.</summary>
public static class NoStoreHeaders
{
    public const string NoStore = "no-store";

    public static IApplicationBuilder UseNoStoreHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[HeaderNames.CacheControl] = NoStore;
                context.Response.Headers[HeaderNames.Pragma] = "no-cache";
                return Task.CompletedTask;
            });
            await next(context);
        });
}
