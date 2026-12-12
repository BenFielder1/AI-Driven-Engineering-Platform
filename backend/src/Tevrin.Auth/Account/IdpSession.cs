using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Auth.Account;

/// <summary>
/// FR-533 (1.0.0): the IdP session, the <c>tevrin.idp</c> cookie (HttpOnly, Secure outside Development, SameSite=Lax,
/// path <c>/</c>, 14 days sliding, security stamp checked every 30 minutes). Besides Identity's claims (id, email, name,
/// security stamp) it carries how the person signed in, which goes into the identity token (FR-530): <c>amr</c>
/// (<c>pwd</c> for a password, <c>ext</c> for a Git host), <c>idp</c> (<c>local</c>, <c>github</c>,
/// <c>gitlab:&lt;instanceId&gt;</c> or <c>bitbucket</c>) and <c>auth_time</c>. The scheme is Identity's application
/// scheme, so the sign-in manager and the security stamp validator work with it.
/// </summary>
public static class IdpSession
{
    public const string Scheme = "Identity.Application";
    public const string CookieName = "tevrin.idp";
    public const string AntiforgeryCookieName = "tevrin.idp.af";

    public const string AmrClaim = "amr";
    public const string IdpClaim = "idp";
    public const string AuthTimeClaim = "auth_time";

    /// <summary><c>amr</c> of a password sign-in.</summary>
    public const string AmrPassword = "pwd";

    /// <summary><c>amr</c> of a Git-host sign-in through a ticket (FR-537, M109).</summary>
    public const string AmrExternal = "ext";

    /// <summary><c>idp</c> of a Tevrin password.</summary>
    public const string IdpLocal = "local";

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    public static readonly TimeSpan SecurityStampInterval = TimeSpan.FromMinutes(30);

    /// <summary>The claims a security stamp refresh keeps (Identity rebuilds the principal from the account).</summary>
    public static readonly IReadOnlyList<string> SessionClaims = [AmrClaim, IdpClaim, AuthTimeClaim];

    /// <summary>Signs <paramref name="user"/> in to the IdP session, recording how (<paramref name="amr"/>,
    /// <paramref name="idp"/>) and when.</summary>
    public static async Task SignInAsync(HttpContext http, SignInManager<AppUser> signIn, AppUser user, string amr, string idp, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(signIn);
        var principal = await signIn.CreateUserPrincipalAsync(user);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaim(new Claim(AmrClaim, amr));
        identity.AddClaim(new Claim(IdpClaim, idp));
        identity.AddClaim(new Claim(AuthTimeClaim, now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64));
        await http.SignInAsync(Scheme, principal, new AuthenticationProperties { IsPersistent = true });
        http.User = principal;
    }

    /// <summary>Copies <see cref="SessionClaims"/> onto a principal Identity rebuilt after a security stamp check.</summary>
    public static Task KeepSessionClaimsAsync(SecurityStampRefreshingPrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.CurrentPrincipal is { } current && context.NewPrincipal?.Identity is ClaimsIdentity identity)
        {
            foreach (var claim in current.Claims.Where(c => SessionClaims.Contains(c.Type)))
            {
                identity.AddClaim(new Claim(claim.Type, claim.Value, claim.ValueType));
            }
        }

        return Task.CompletedTask;
    }
}
