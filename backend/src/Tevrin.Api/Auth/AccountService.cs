using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;

namespace Tevrin.Api.Auth;

/// <summary>
/// Account creation and the <c>tevrin.auth</c> cookie sign-in, shared by password registration and Git-host sign-in.
/// FR-533 (1.0.0): the account rules (first account Admin under the advisory lock, the password policy, lockout) live in
/// <see cref="TevrinAccounts"/> (<c>Tevrin.Platform</c>), shared with the auth host; this keeps the API's cookie.
/// </summary>
public sealed class AccountService(TevrinAccounts accounts, SignInManager<AppUser> signIn)
{
    /// <summary>The account advisory lock (<see cref="TevrinAccounts.AccountsLockKey"/>).</summary>
    public const long AccountsLockKey = TevrinAccounts.AccountsLockKey;

    /// <inheritdoc cref="TevrinAccounts.CreateAsync"/>
    public Task<IdentityResult> CreateAsync(AppUser user, string? password, CancellationToken cancellationToken) =>
        accounts.CreateAsync(user, password, cancellationToken);

    /// <inheritdoc cref="TevrinAccounts.LockAccountsAsync"/>
    public Task LockAccountsAsync(CancellationToken cancellationToken) => accounts.LockAccountsAsync(cancellationToken);

    /// <summary>Signs the user in with the persistent (sliding 14-day) auth cookie and refreshes the antiforgery
    /// tokens for the new identity.</summary>
    public async Task SignInAsync(HttpContext httpContext, AppUser user)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var principal = await signIn.CreateUserPrincipalAsync(user);
        await httpContext.SignInAsync(IdentityConstants.ApplicationScheme, principal, new AuthenticationProperties { IsPersistent = true });
        httpContext.User = principal;
        AntiforgeryProtection.IssueTokens(httpContext);
    }

    public async Task SignOutAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        await httpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        httpContext.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity());
        AntiforgeryProtection.IssueTokens(httpContext);
    }
}

/// <summary>
/// FR-535, §4.123: only same-site relative return URLs are followed after sign-in (no open redirects). A return URL is a
/// local path: it can't start with <c>//</c> or <c>/\</c>, carry a control character, or be <c>/login</c>,
/// <c>/register</c> (which would start sign-in again) or <c>/api…</c>. Anything else becomes <see cref="Default"/>.
/// </summary>
public static class ReturnUrls
{
    /// <summary>Where a refused or missing return URL lands.</summary>
    public const string Default = "/home";

    public static string Sanitize(string? returnUrl) => IsLocal(returnUrl) && !IsSignInOrApi(returnUrl!) ? returnUrl! : Default;

    /// <summary><c>/login</c>, <c>/register</c> (with a query, fragment or sub-path) and anything under <c>/api</c>.</summary>
    public static bool IsSignInOrApi(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.StartsWith("/api", StringComparison.OrdinalIgnoreCase) || IsPage(url, "/login") || IsPage(url, "/register");

        static bool IsPage(string url, string page) =>
            url.StartsWith(page, StringComparison.OrdinalIgnoreCase)
            && (url.Length == page.Length || url[page.Length] is '/' or '?' or '#');
    }

    public static bool IsLocal(string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/')
        {
            return false;
        }

        if (url.Length == 1)
        {
            return true;
        }

        // "//host" and "/\host" are protocol-relative; control characters can smuggle either.
        return url[1] is not ('/' or '\\') && !url.Any(char.IsControl);
    }
}
