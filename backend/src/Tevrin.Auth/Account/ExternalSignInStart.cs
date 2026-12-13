using System.Security.Cryptography;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Auth.Account;

/// <summary>
/// FR-537, §4.125 (1.0.0, M109): a "Continue with …" button on the Sign in page.
/// <c>GET /account/external/start?provider=…&amp;ReturnUrl=…</c> sets the binding cookie <c>tevrin.idp.bind</c> (a random
/// value; HttpOnly, SameSite=Lax, path <c>/account</c>, 10 minutes; Secure outside Development) and redirects to the
/// provider's start route on the web origin (<c>sign_in_providers.start_path</c>) with <c>idpBinding</c> = SHA-256 of the
/// value and <c>returnUrl</c> = the interrupted authorization request (only a local <c>/connect/authorize?…</c> URL).
/// An unknown or disabled provider goes back to the Sign in page.
/// </summary>
public static class ExternalSignInStart
{
    public const string Path = "/account/external/start";

    /// <summary>The start link of <paramref name="providerKey"/>, carrying the followable return URL.</summary>
    public static string Link(string providerKey, string? followableReturnUrl)
    {
        ArgumentNullException.ThrowIfNull(providerKey);
        return Path + "?provider=" + Uri.EscapeDataString(providerKey)
            + (followableReturnUrl is null ? string.Empty : "&ReturnUrl=" + Uri.EscapeDataString(followableReturnUrl));
    }

    /// <summary>Where the browser goes (pure): <paramref name="webHome"/> + the start path, with the binding and return URL.</summary>
    public static string Target(string webHome, string startPath, string bindingHash, string? followableReturnUrl)
    {
        ArgumentNullException.ThrowIfNull(webHome);
        ArgumentNullException.ThrowIfNull(startPath);
        var separator = startPath.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return webHome.TrimEnd('/') + startPath + separator + "idpBinding=" + bindingHash
            + (followableReturnUrl is null ? string.Empty : "&returnUrl=" + Uri.EscapeDataString(followableReturnUrl));
    }

    public static IEndpointRouteBuilder MapExternalSignInStart(this IEndpointRouteBuilder app, bool development)
    {
        app.MapGet(Path, async (string? provider, string? returnUrl, HttpContext http, SignInProviderStore providers, AuthWebLinks links, CancellationToken cancellationToken) =>
        {
            var followable = AuthReturnUrls.Followable(returnUrl);
            if (await providers.FindEnabledAsync(provider, cancellationToken) is not { } entry || !entry.StartPath.StartsWith('/'))
            {
                return Results.Redirect("/account/signin" + (followable is null ? string.Empty : "?ReturnUrl=" + Uri.EscapeDataString(followable)));
            }

            var binding = SignInTicketRules.Format(RandomNumberGenerator.GetBytes(SignInTicketRules.SecretBytes));
            http.Response.Cookies.Append(SignInTicketRules.BindingCookieName, binding, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Path = SignInTicketRules.BindingCookiePath,
                MaxAge = SignInTicketRules.BindingLifetime,
                IsEssential = true,
                Secure = !development || http.Request.IsHttps,
            });
            return Results.Redirect(Target(links.Home, entry.StartPath, SignInTicketRules.Hash(binding), followable));
        }).ExcludeFromDescription();
        return app;
    }
}
