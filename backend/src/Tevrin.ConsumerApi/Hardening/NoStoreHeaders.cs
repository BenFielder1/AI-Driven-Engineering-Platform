using Microsoft.Net.Http.Headers;

namespace Tevrin.ConsumerApi.Hardening;

/// <summary>SPEC §8: consumer API answers carry run data and are per app, so no cache keeps them
/// (<c>Cache-Control: no-store</c>).</summary>
public static class NoStoreHeaders
{
    public const string NoStore = "no-store";

    public static IApplicationBuilder UseNoStore(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[HeaderNames.CacheControl] = NoStore;
                return Task.CompletedTask;
            });
            await next(context);
        });
}
