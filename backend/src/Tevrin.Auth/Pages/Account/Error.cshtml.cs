using Microsoft.AspNetCore.Mvc;
using Tevrin.Auth.Account;
using Tevrin.Auth.Server;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Auth.Pages.Account;

/// <summary>
/// FR-532, §4.123, §7.2: <c>/account/error</c>. A plain sentence for each case (a developer app's or an unknown client,
/// an unregistered redirect URI, and the sign-in ticket cases of §4.125) and "Sign in again". The errors
/// answer 400.
/// </summary>
public sealed class ErrorModel(AuthWebLinks links) : AccountPageModel(links)
{
    public const string Fallback = "We couldn't finish signing you in.";

    [BindProperty(SupportsGet = true)]
    public string? Reason { get; set; }

    public string Message { get; private set; } = Fallback;

    /// <summary>FR-537, §4.125: the reasons of the sign-in ticket errors.</summary>
    public const string TicketUsed = "ticket_used";
    public const string TicketExpired = "ticket_expired";
    public const string TicketFailed = "ticket_failed";

    /// <summary>The sentence for each reason (pure).</summary>
    public static string MessageFor(string? reason) => reason switch
    {
        AuthorizeRequestRules.ErrorPageReasons.UnauthorizedClient => "This app can't use Tevrin to sign people in.",
        AuthorizeRequestRules.ErrorPageReasons.UnknownClient => "This sign-in request came from an app Tevrin doesn't know.",
        AuthorizeRequestRules.ErrorPageReasons.InvalidRedirectUri => "This sign-in request asked to return to an address Tevrin doesn't know.",
        TicketUsed => SignInTicketRules.ErrorMessage(SignInTicketOutcome.AlreadyUsed)!,
        TicketExpired => SignInTicketRules.ErrorMessage(SignInTicketOutcome.Expired)!,
        TicketFailed => SignInTicketRules.ErrorMessage(SignInTicketOutcome.BindingMismatch)!,
        _ => Fallback,
    };

    /// <summary>FR-537: the Error page reason of a ticket outcome (pure).</summary>
    public static string ReasonFor(SignInTicketOutcome outcome) => outcome switch
    {
        SignInTicketOutcome.AlreadyUsed => TicketUsed,
        SignInTicketOutcome.Expired => TicketExpired,
        _ => TicketFailed,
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
