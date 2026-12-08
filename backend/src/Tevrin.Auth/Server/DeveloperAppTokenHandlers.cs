using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Apps;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-473, §4.110 "disabled app": a client whose developer app is disabled gets 401 <c>invalid_client</c>, before its
/// scopes are looked at (<see cref="ScopePermissionHandler"/>). The refusal is audited like any failed client
/// authentication (<see cref="TokenErrorAuditHandler"/>). Runs after client authentication and the per-client rate limit
/// (<see cref="Hardening.ClientRateLimitHandler"/>). A deleted app has no client left, so OpenIddict refuses it.
/// </summary>
public sealed class DisabledAppHandler(TevrinDbContext db) : IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    public const string Description = "The client application is disabled.";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .UseScopedHandler<DisabledAppHandler>()
            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateAuthentication.Descriptor.Order + 600)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(context.ClientId))
        {
            return;
        }

        var status = await db.DeveloperApps.AsNoTracking()
            .Where(a => a.ClientId == context.ClientId)
            .Select(a => (DeveloperAppStatus?)a.Status)
            .FirstOrDefaultAsync(context.CancellationToken);
        if (DeveloperAppRules.IsRefusedAtTokenEndpoint(status is { } known ? known == DeveloperAppStatus.Disabled : null))
        {
            context.Reject(error: Errors.InvalidClient, description: Description);
        }
    }
}

/// <summary>FR-476: records when an app last got a token (<c>developer_apps.last_used_at</c>), at most every
/// <see cref="DeveloperAppRules.LastUsedResolution"/>, after the token's principal is built.</summary>
public sealed class AppLastUsedHandler(TevrinDbContext db, TimeProvider time) : IOpenIddictServerHandler<HandleTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleTokenRequestContext>()
            .UseScopedHandler<AppLastUsedHandler>()
            .SetOrder(ClientCredentialsHandler.Descriptor.Order + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(HandleTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Principal is null || !context.Request.IsClientCredentialsGrantType() || string.IsNullOrEmpty(context.ClientId))
        {
            return;
        }

        var now = time.GetUtcNow();
        var threshold = now - DeveloperAppRules.LastUsedResolution;
        await db.DeveloperApps
            .Where(a => a.ClientId == context.ClientId && (a.LastUsedAt == null || a.LastUsedAt <= threshold))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.LastUsedAt, now), context.CancellationToken);
    }
}
