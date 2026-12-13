using System.Threading.RateLimiting;
using Microsoft.AspNetCore;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using Tevrin.Auth.Configuration;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Hardening;

/// <summary>
/// FR-477: the per-client token limit (<c>Auth:RateLimits:TokenPerClientPerMinute</c>, 30 a minute), counted only once
/// the client has authenticated, so a caller with a wrong secret can't spend a real client's budget (its attempts count
/// against its own IP and (client id, IP) limits, <see cref="AuthRateLimits"/>). Runs right after OpenIddict's client
/// authentication; over the limit it answers 429 itself and ends the request.
/// </summary>
public sealed class ClientRateLimitHandler(ClientTokenRateLimiter limiter, IOptions<AuthServerOptions> options) : IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .UseSingletonHandler<ClientRateLimitHandler>()
            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateAuthentication.Descriptor.Order + 500)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // FR-531: the web client (every sign-in's code exchange) isn't one app's budget; AuthRateLimits gives it its own.
        if (string.IsNullOrEmpty(context.ClientId)
            || string.Equals(context.ClientId, options.Value.WebClient.ClientId, StringComparison.Ordinal)
            || context.Transaction.GetHttpRequest() is not { } request)
        {
            return;
        }

        using var lease = limiter.Acquire(context.ClientId);
        if (lease.IsAcquired)
        {
            return;
        }

        await AuthRateLimits.WriteTooManyRequestsAsync(request.HttpContext, lease, context.CancellationToken);
        context.HandleRequest();
    }
}

/// <summary>FR-477: fixed one-minute windows per authenticated client id (in memory, per process).</summary>
public sealed class ClientTokenRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public ClientTokenRateLimiter(IOptions<AuthServerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var permits = options.Value.RateLimits.TokenPerClientPerMinute;
        _limiter = PartitionedRateLimiter.Create<string, string>(clientId =>
            RateLimitPartition.GetFixedWindowLimiter(clientId, _ => AuthRateLimits.WindowOptions(permits, TimeSpan.FromMinutes(1))));
    }

    /// <summary>One permit for <paramref name="clientId"/>; not acquired when its window is spent.</summary>
    public RateLimitLease Acquire(string clientId) => _limiter.AttemptAcquire(clientId);

    public void Dispose() => _limiter.Dispose();
}
