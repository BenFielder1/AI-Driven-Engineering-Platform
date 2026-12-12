using Microsoft.AspNetCore.Mvc;
using Tevrin.Auth.Account;
using Tevrin.Auth.Server;

namespace Tevrin.Auth.Pages.Account;

/// <summary>
/// FR-532, §4.123, §7.2: <c>/account/error</c>. A plain sentence for each case (a developer app's or an unknown client,
/// an unregistered redirect URI; M109 adds the sign-in ticket cases of §4.125) and "Sign in again". The request errors
/// answer 400.
/// </summary>
public sealed class ErrorModel(AuthWebLinks links) : AccountPageModel(links)
{
    public const string Fallback = "We couldn't finish signing you in.";

    [BindProperty(SupportsGet = true)]
    public string? Reason { get; set; }

    public string Message { get; private set; } = Fallback;

    /// <summary>The sentence for each reason (pure).</summary>
    public static string MessageFor(string? reason) => reason switch
    {
        AuthorizeRequestRules.ErrorPageReasons.UnauthorizedClient => "This app can't use Tevrin to sign people in.",
        AuthorizeRequestRules.ErrorPageReasons.UnknownClient => "This sign-in request came from an app Tevrin doesn't know.",
        AuthorizeRequestRules.ErrorPageReasons.InvalidRedirectUri => "This sign-in request asked to return to an address Tevrin doesn't know.",
        _ => Fallback,
    };

    public void OnGet()
    {
        Message = MessageFor(Reason);
        if (!ReferenceEquals(Message, Fallback))
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
        }
    }
}
