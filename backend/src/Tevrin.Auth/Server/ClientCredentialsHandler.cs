using System.Security.Claims;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using Tevrin.Auth.Configuration;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-469: answers an authenticated client-credentials request (the client and its scopes are already checked) with the
/// access token's principal: <c>sub</c> and <c>client_id</c> = the client id, the granted scopes, and the consumer API
/// as the audience (<c>Auth:ConsumerAudience</c>). OpenIddict adds <c>iss</c>, <c>jti</c>, <c>iat</c> and <c>exp</c>
/// and signs it as an <c>at+jwt</c>.
/// </summary>
public sealed class ClientCredentialsHandler(IOptions<AuthServerOptions> options) : IOpenIddictServerHandler<HandleTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleTokenRequestContext>()
            .UseSingletonHandler<ClientCredentialsHandler>()
            .SetOrder(OpenIddictServerHandlers.Exchange.AttachPrincipal.Descriptor.Order + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(HandleTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Request.IsClientCredentialsGrantType() || string.IsNullOrEmpty(context.ClientId))
        {
            return ValueTask.CompletedTask;
        }

        var audience = options.Value.ConsumerAudience!;
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, context.ClientId);
        identity.SetClaim(Claims.ClientId, context.ClientId);

        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(context.Request.GetScopes());
        principal.SetResources(audience);
        principal.SetAudiences(audience);
        principal.SetDestinations(static _ => [Destinations.AccessToken]);

        context.SignIn(principal);
        AuthTelemetry.TokenIssued();
        return ValueTask.CompletedTask;
    }
}
