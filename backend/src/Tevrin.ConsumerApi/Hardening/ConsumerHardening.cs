using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Tevrin.ConsumerApi.Configuration;
using Tevrin.ConsumerApi.Errors;
using Tevrin.ConsumerApi.Security;

namespace Tevrin.ConsumerApi.Hardening;

/// <summary>
/// FR-495, §4.113: the consumer API's request limits. Every request under <c>/v1</c> counts against a fixed one-minute
/// window per client (<c>Consumer:Limits:RequestsPerMinute</c>, 120): the token's client id once authentication has run,
/// otherwise the caller's address, so requests without a valid token can't spend an app's budget. Over it: 429
/// <c>RATE_LIMITED</c> with <c>Retry-After</c>. Request bodies are capped at 1 MB on every route (Kestrel's limit, and a
/// <c>Content-Length</c> check that also holds behind any server).
/// </summary>
public static class ConsumerHardening
{
    /// <summary>FR-495: the largest request body, 1 MB.</summary>
    public const long MaxRequestBodyBytes = 1024 * 1024;

    public static IServiceCollection AddConsumerRateLimits(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(Partition);
            options.OnRejected = (context, _) => ConsumerProblems.WriteRateLimitedAsync(
                context.HttpContext,
                context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : null);
        });

    /// <summary>The partition a request counts against: <c>client:&lt;id&gt;</c>, <c>address:&lt;ip&gt;</c>, or none outside
    /// <c>/v1</c> (health probes).</summary>
    public static string? PartitionKey(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Request.Path.StartsWithSegments("/v1", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return context.User.Identity?.IsAuthenticated == true && ConsumerCallers.ClientId(context.User) is { } clientId
            ? "client:" + clientId
            : "address:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }

    /// <summary>FR-495: refuses a declared body over <see cref="MaxRequestBodyBytes"/> with 413 before anything reads it,
    /// and caps a streamed one at the same size.</summary>
    public static IApplicationBuilder UseRequestBodyCap(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.Request.ContentLength > MaxRequestBodyBytes)
            {
                context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await ConsumerProblems.WriteTooLargeAsync(context, MaxRequestBodyBytes);
                return;
            }

            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = MaxRequestBodyBytes;
            }

            await next(context);
        });

    private static RateLimitPartition<string> Partition(HttpContext context)
    {
        if (PartitionKey(context) is not { } key)
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        var permits = context.RequestServices.GetRequiredService<IOptions<ConsumerLimitOptions>>().Value.RequestsPerMinute;
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }
}
