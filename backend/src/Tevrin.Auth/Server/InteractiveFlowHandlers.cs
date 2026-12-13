using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using Tevrin.Auth.Account;
using Tevrin.Auth.Configuration;
using Tevrin.Infrastructure.Persistence.Identity;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-530, FR-531, §4.123: applies <see cref="AuthorizeRequestRules"/> to every authorization request before OpenIddict's
/// own checks. OpenIddict shows its own errors on the server and never redirects them, so the table's redirect rows
/// (no or <c>plain</c> code challenge, …) are answered here: a 302 to the registered <c>redirect_uri</c> with
/// <c>error</c> and <c>state</c>. The Error page rows (a developer app, an unknown client, an unregistered
/// <c>redirect_uri</c>) go to <c>/account/error</c> on <c>auth</c>. No code is issued either way.
/// </summary>
public sealed class AuthorizeRequestHandler(IOptions<AuthServerOptions> options) : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>
{
    public const string ErrorPagePath = "/account/error";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateAuthorizationRequestContext>()
            .UseSingletonHandler<AuthorizeRequestHandler>()
            .SetOrder(int.MinValue + 50_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Transaction.GetHttpRequest() is not { } http)
        {
            return ValueTask.CompletedTask;
        }

        var request = context.Request;
        var decision = AuthorizeRequestRules.Evaluate(
            new AuthorizeRequestFacts(
                request.ClientId,
                request.RedirectUri,
                request.ResponseType,
                request.ResponseMode,
                request.Scope,
                request.CodeChallenge,
                request.CodeChallengeMethod),
            options.Value.WebClient);

        switch (decision.Outcome)
        {
            case AuthorizeOutcome.ErrorPage:
                http.HttpContext.Response.Redirect(ErrorPagePath + "?reason=" + Uri.EscapeDataString(decision.Error!));
                context.HandleRequest();
                break;
            case AuthorizeOutcome.RedirectError:
                http.HttpContext.Response.Redirect(AuthorizeRequestRules.ErrorRedirect(request.RedirectUri!, decision.Error!, decision.Description, request.State));
                context.HandleRequest();
                break;
            case AuthorizeOutcome.Continue:
            default:
                break;
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// FR-536, §6 (<c>/connect/endsession</c>): a <c>post_logout_redirect_uri</c> that isn't one of the web client's
/// registered ones isn't followed and isn't an error: the IdP session ends and the browser sees Signed out. A registered
/// one goes through OpenIddict, then <see cref="AuthorizeEndpoints"/>.
/// </summary>
public sealed class EndSessionRequestHandler(IOptions<AuthServerOptions> options) : IOpenIddictServerHandler<ValidateEndSessionRequestContext>
{
    public const string SignedOutPath = "/account/signedout";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateEndSessionRequestContext>()
            .UseSingletonHandler<EndSessionRequestHandler>()
            .SetOrder(int.MinValue + 50_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ValidateEndSessionRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var uri = context.Request.PostLogoutRedirectUri;
        if (string.IsNullOrEmpty(uri)
            || options.Value.WebClient.PostLogoutRedirectUris.Contains(uri, StringComparer.Ordinal)
            || context.Transaction.GetHttpRequest() is not { } http)
        {
            return;
        }

        await http.HttpContext.SignOutAsync(IdpSession.Scheme);
        http.HttpContext.Response.Redirect(SignedOutPath);
        context.HandleRequest();
    }
}

/// <summary>
/// FR-530, §4.123: the code exchange. OpenIddict has already checked the client and its secret, that the code is
/// unused, unexpired and bound to this client, <c>redirect_uri</c> and PKCE verifier (a second redemption gets
/// <c>invalid_grant</c>). This handler also refuses a code whose account was deleted or locked out since, and answers
/// with the principal the code carries: the identity token's claims, and an access token with no resource or audience
/// that <c>api</c> or <c>consumer-api</c> would accept.
/// </summary>
public sealed class AuthorizationCodeHandler(UserManager<AppUser> users) : IOpenIddictServerHandler<HandleTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<HandleTokenRequestContext>()
            .UseScopedHandler<AuthorizationCodeHandler>()
            .SetOrder(OpenIddictServerHandlers.Exchange.AttachPrincipal.Descriptor.Order + 900)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(HandleTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Request.IsAuthorizationCodeGrantType() || (context.AuthorizationCodePrincipal ?? context.Principal) is not { } principal)
        {
            return;
        }

        var subject = principal.GetClaim(Claims.Subject);
        var user = subject is null ? null : await users.FindByIdAsync(subject);
        if (user is null || await users.IsLockedOutAsync(user))
        {
            context.Reject(error: Errors.InvalidGrant, description: "The account can no longer sign in.");
            return;
        }

        context.SignIn(principal);
        AuthTelemetry.TokenIssued();
    }
}
