using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tevrin.Auth.Account;

namespace Tevrin.Auth.Pages.Account;

/// <summary>
/// FR-532: what the sign-in pages share: the <c>ReturnUrl</c> (followed only when it is a local
/// <c>/connect/authorize?…</c> URL, <see cref="AuthReturnUrls"/>), the links between the pages that keep it, and the
/// web app's links.
/// </summary>
public abstract class AccountPageModel(AuthWebLinks links) : PageModel
{
    /// <summary>The §7.2 copy of a 429.</summary>
    public const string TooManyRequests = "Too many requests. Wait a minute and try again.";

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public AuthWebLinks Links => links;

    /// <summary>After a sign-in whose <see cref="ReturnUrl"/> isn't followed: "You're signed in. Go to Tevrin".</summary>
    public bool SignedIn { get; protected set; }

    /// <summary><see cref="ReturnUrl"/> when it may be followed, else <see langword="null"/>.</summary>
    public string? FollowableReturnUrl => AuthReturnUrls.Followable(ReturnUrl);

    /// <summary><paramref name="pagePath"/> carrying the followable <see cref="ReturnUrl"/>, if any.</summary>
    public string PageLink(string pagePath) =>
        FollowableReturnUrl is { } returnUrl ? pagePath + "?ReturnUrl=" + Uri.EscapeDataString(returnUrl) : pagePath;

    /// <summary>After signing in: back to the authorization request, or the signed-in state of this page.</summary>
    protected IActionResult AfterSignIn()
    {
        if (FollowableReturnUrl is { } returnUrl)
        {
            return LocalRedirect(returnUrl);
        }

        SignedIn = true;
        return Page();
    }

    /// <summary>A 429 answer that keeps the form (§7.2).</summary>
    protected void RateLimited(int retryAfterSeconds)
    {
        Response.StatusCode = StatusCodes.Status429TooManyRequests;
        Response.Headers.RetryAfter = retryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
