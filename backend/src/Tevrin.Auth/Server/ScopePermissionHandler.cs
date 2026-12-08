using OpenIddict.Abstractions;
using OpenIddict.Server;
using Tevrin.Platform.Domain.Access;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-470, SPEC §8.1: OpenIddict's own scope checks answer <c>invalid_scope</c> for an unknown scope but
/// <c>invalid_request</c> for one the client lacks, which tells a caller that a private pack exists. They are turned off
/// (<c>DisableScopeValidation</c>, <c>IgnoreScopePermissions</c>) and this handler, at the place of OpenIddict's scope
/// permission check (after client authentication), answers both with the same <c>invalid_scope</c>
/// (<see cref="ScopeRequestRules"/>).
/// </summary>
public sealed class ScopePermissionHandler(IOpenIddictApplicationManager applications, IOpenIddictScopeManager scopes)
    : IOpenIddictServerHandler<ValidateTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateTokenRequestContext>()
            .UseScopedHandler<ScopePermissionHandler>()
            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateScopePermissions.Descriptor.Order)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var requested = context.Request.GetScopes();
        if (requested.IsDefaultOrEmpty)
        {
            return;
        }

        var permissions = await PermissionsAsync(context.ClientId, context.CancellationToken);
        var known = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var scope in scopes.FindByNamesAsync(requested, context.CancellationToken))
        {
            if (await scopes.GetNameAsync(scope, context.CancellationToken) is { } name)
            {
                known.Add(name);
            }
        }

        if (!ScopeRequestRules.IsAllowed(requested, known, permissions))
        {
            context.Reject(error: Errors.InvalidScope, description: ScopeRequestRules.InvalidScopeDescription);
        }
    }

    private async ValueTask<IEnumerable<string>> PermissionsAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(clientId) || await applications.FindByClientIdAsync(clientId, cancellationToken) is not { } application)
        {
            return [];
        }

        return await applications.GetPermissionsAsync(application, cancellationToken);
    }
}
