using System.Collections.Immutable;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Tevrin.Auth.Account;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.Auth.Server;

/// <summary>
/// FR-530, FR-533, §4.123: the authorize and end-session endpoints, reached once OpenIddict has validated the request
/// (pass-through). Authorize:
/// <list type="bullet">
/// <item><c>prompt=login</c>, or no <c>tevrin.idp</c> session: the Sign in page, which comes back to the same request
/// (without <c>prompt</c>);</item>
/// <item><c>prompt=create</c> and no session: the Create an account page; with a session it is ignored (no second
/// account);</item>
/// <item>a session whose account is gone, locked out or has a new security stamp ends, and the Sign in page follows;</item>
/// <item>otherwise a code for the session's user: the identity token carries <c>sub</c>, <c>email</c>,
/// <c>email_verified</c>, <c>name</c>, <c>auth_time</c>, <c>amr</c> and <c>idp</c> (OpenIddict adds <c>nonce</c>); the
/// access token has no resource or audience.</item>
/// </list>
/// End session clears <c>tevrin.idp</c> and goes to the registered <c>post_logout_redirect_uri</c>, else Signed out.
/// </summary>
public static class AuthorizeEndpoints
{
    public const string PromptLogin = "login";
    public const string PromptCreate = "create";
    public const string PromptNone = "none";
    public const string SignInPath = "/account/signin";
    public const string RegisterPath = "/account/register";

    public static IEndpointRouteBuilder MapAuthorizeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapMethods("/" + AuthServerSetup.AuthorizationEndpointPath, [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync).ExcludeFromDescription();
        app.MapMethods("/" + AuthServerSetup.EndSessionEndpointPath, [HttpMethods.Get, HttpMethods.Post], (Func<HttpContext, Task<IResult>>)EndSessionAsync).ExcludeFromDescription();
        return app;
    }

    /// <summary>A sign-in page for the interrupted request <paramref name="returnUrl"/>.</summary>
    public static string PageFor(string pagePath, string returnUrl) => pagePath + "?ReturnUrl=" + Uri.EscapeDataString(returnUrl);

    private static async Task<IResult> AuthorizeAsync(
        HttpContext http, TevrinAccounts accounts, IOptions<IdentityOptions> identityOptions, CancellationToken cancellationToken)
    {
        var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The authorization request can't be read.");
        var returnUrl = await ReturnUrlAsync(http, cancellationToken);
        var promptNone = request.HasPromptValue(PromptNone);

        if (request.HasPromptValue(PromptLogin))
        {
            return Results.Redirect(PageFor(SignInPath, returnUrl));
        }

        var session = await http.AuthenticateAsync(IdpSession.Scheme);
        var user = session is { Succeeded: true, Principal: { } current } ? await SessionUserAsync(current, accounts, identityOptions.Value) : null;
        if (user is null)
        {
            if (session.Succeeded)
            {
                // §4.123: the account is gone or locked out, or its security stamp changed: the session ends.
                await http.SignOutAsync(IdpSession.Scheme);
            }

            if (promptNone)
            {
                return Results.Forbid(
                    new AuthenticationProperties(new Dictionary<string, string?>
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.LoginRequired,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "Sign in to continue.",
                    }),
                    [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
            }

            return Results.Redirect(PageFor(request.HasPromptValue(PromptCreate) && !session.Succeeded ? RegisterPath : SignInPath, returnUrl));
        }

        return Results.SignIn(Principal(user, session.Principal!, request.GetScopes()), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> EndSessionAsync(HttpContext http)
    {
        await http.SignOutAsync(IdpSession.Scheme);
        return Results.SignOut(
            new AuthenticationProperties { RedirectUri = EndSessionRequestHandler.SignedOutPath },
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    private static async Task<AppUser?> SessionUserAsync(ClaimsPrincipal session, TevrinAccounts accounts, IdentityOptions identity)
    {
        return Guid.TryParse(session.FindFirstValue(identity.ClaimsIdentity.UserIdClaimType), out var userId)
            ? await accounts.FindSessionUserAsync(userId, session.FindFirstValue(identity.ClaimsIdentity.SecurityStampClaimType))
            : null;
    }

    /// <summary>The identity token's principal (FR-530): only the requested <c>openid email profile</c> scopes, every
    /// claim to the identity token only (OpenIddict always adds <c>sub</c> to both tokens).</summary>
    public static ClaimsPrincipal Principal(AppUser user, ClaimsPrincipal session, ImmutableArray<string> requestedScopes)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(session);
        var scopes = requestedScopes.Where(AuthorizeRequestRules.AllowedScopes.Contains).Distinct(StringComparer.Ordinal).ToImmutableArray();
        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id.ToString());
        if (scopes.Contains(Scopes.Email))
        {
            identity.SetClaim(Claims.Email, user.Email);
            identity.SetClaim(Claims.EmailVerified, user.EmailConfirmed);
        }

        if (scopes.Contains(Scopes.Profile))
        {
            identity.SetClaim(Claims.Name, user.Name);
        }

        var authTime = long.TryParse(session.FindFirstValue(IdpSession.AuthTimeClaim), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? seconds
            : (long?)null;
        identity.SetClaim(Claims.AuthenticationTime, authTime);
        identity.SetClaims(Claims.AuthenticationMethodReference, new JsonArray(session.FindFirstValue(IdpSession.AmrClaim) ?? IdpSession.AmrPassword));
        identity.SetClaim(IdpSession.IdpClaim, session.FindFirstValue(IdpSession.IdpClaim) ?? IdpSession.IdpLocal);
        identity.SetScopes(scopes);
        identity.SetDestinations(static _ => [Destinations.IdentityToken]);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>The request to come back to after a sign-in page: this authorize request without <c>prompt</c>, as a
    /// local <c>/connect/authorize?…</c> URL (a POSTed request becomes a GET).</summary>
    private static async Task<string> ReturnUrlAsync(HttpContext http, CancellationToken cancellationToken)
    {
        IEnumerable<KeyValuePair<string, StringValues>> parameters = HttpMethods.IsPost(http.Request.Method) && http.Request.HasFormContentType
            ? await http.Request.ReadFormAsync(cancellationToken)
            : http.Request.Query;
        var query = QueryString.Create(parameters.Where(p => !string.Equals(p.Key, Parameters.Prompt, StringComparison.Ordinal)));
        return "/" + AuthServerSetup.AuthorizationEndpointPath + query.ToUriComponent();
    }
}
