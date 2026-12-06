using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-470, §4.110, §6 (<c>POST /connect/token</c> → <c>{ access_token, token_type, expires_in, scope }</c>): a token
/// response always names the granted pack scopes. RFC 6749 §5.1 lets a server leave <c>scope</c> out when it equals the
/// request, and OpenIddict does; the spec's wire format lists it, so it is added back. A request with no scope still gets
/// no <c>scope</c> (§4.110 "no scope"). Granted equals requested: <see cref="ScopePermissionHandler"/> refuses the whole
/// request otherwise.
/// </summary>
public sealed class GrantedScopeResponseHandler : IOpenIddictServerHandler<ApplyTokenResponseContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyTokenResponseContext>()
            .UseSingletonHandler<GrantedScopeResponseHandler>()
            .SetOrder(int.MinValue + 100_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ApplyTokenResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(context.Response.Error)
            && string.IsNullOrEmpty(context.Response.Scope)
            && !string.IsNullOrEmpty(context.Response.AccessToken)
            && context.Request?.GetScopes() is { IsDefaultOrEmpty: false } scopes)
        {
            context.Response.Scope = string.Join(' ', scopes);
        }

        return ValueTask.CompletedTask;
    }
}
