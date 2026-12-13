using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Tevrin.Auth.Account;
using Tevrin.Auth.Hardening;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Auth.Pages.Account;

/// <summary>
/// FR-537, §4.125, §7.2 (1.0.0, M109): <c>/account/external?ticket=…</c>, where a Git-host sign-in done in <c>api</c> arrives.
/// The ticket is redeemed by <see cref="SignInTicketRules.Redeem"/> against the browser's <c>tevrin.idp.bind</c> cookie:
/// a <c>sign_in</c> ticket sets <c>tevrin.idp</c> (<c>amr=ext</c>, the ticket's <c>idp</c>) and continues the authorization
/// request; a <c>link</c> ticket shows "Link &lt;host&gt; to your account" (the matched account's email and a password
/// field). The right password adds the Git-host login, confirms the ticket, sets <c>tevrin.idp</c> and sends the browser to
/// <c>api</c>'s <c>/api/auth/{host}/link/complete?ticket=…</c>; the third wrong password burns the ticket, and each counts
/// toward the account's lockout. Errors go to the Error page; unknown tickets count toward a per-IP limit (10 a minute).
/// The ticket is never logged.
/// </summary>
public sealed partial class ExternalModel(
    SignInTicketStore tickets,
    SignInProviderStore providers,
    GitHostLoginLinker linker,
    TevrinAccounts accounts,
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    AccountRateLimiter limiter,
    AuthWebLinks links,
    TimeProvider time,
    ILogger<ExternalModel> logger) : AccountPageModel(links)
{
    [BindProperty(SupportsGet = true)]
    public string? Ticket { get; set; }

    /// <summary>Never rendered back into the page.</summary>
    [BindProperty]
    public string? Password { get; set; }

    /// <summary>The Git host's name, e.g. "GitHub".</summary>
    public string HostName { get; private set; } = string.Empty;

    /// <summary>The matched account's email.</summary>
    public string Email { get; private set; } = string.Empty;

    public string? PasswordError { get; private set; }

    /// <summary>Set when the page answers 429.</summary>
    public string? FormError { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (limiter.IsExhausted(AccountAction.UnknownTicket, HttpContext))
        {
            return TooMany();
        }

        var stored = await tickets.FindAsync(Ticket, cancellationToken);
        var outcome = SignInTicketRules.Redeem(State(stored), Binding, time.GetUtcNow());
        switch (outcome)
        {
            case SignInTicketOutcome.SignIn:
                return await SignInAsync(stored!, cancellationToken);
            case SignInTicketOutcome.ShowLinkPage:
                return await LinkPageAsync(stored!, cancellationToken);
            case SignInTicketOutcome.Unknown:
                using (limiter.Acquire(AccountAction.UnknownTicket, HttpContext))
                {
                    return Failed(outcome);
                }

            default:
                return await FailAsync(stored, outcome, cancellationToken);
        }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var stored = await tickets.FindAsync(Ticket, cancellationToken);
        var now = time.GetUtcNow();
        var before = SignInTicketRules.Redeem(State(stored), Binding, now);
        var user = stored is null ? null : await users.FindByIdAsync(stored.UserId.ToString());
        if (before != SignInTicketOutcome.ShowLinkPage || user is null || string.IsNullOrEmpty(stored!.ProviderKey))
        {
            return await FailAsync(stored, before == SignInTicketOutcome.ShowLinkPage ? SignInTicketOutcome.BindingMismatch : before, cancellationToken);
        }

        if (string.IsNullOrEmpty(Password) || Password.Length > TevrinAccounts.MaxPasswordLength)
        {
            PasswordError = string.IsNullOrEmpty(Password) ? "Enter your password." : SignInTicketRules.WrongPasswordMessage;
            return await LinkPageAsync(stored, cancellationToken);
        }

        var check = await accounts.CheckUserPasswordAsync(user, Password);
        var outcome = SignInTicketRules.LinkPassword(State(stored), Binding, now, check.Succeeded, stored.PasswordAttempts);
        switch (outcome)
        {
            case SignInTicketOutcome.Linked:
                if (!await linker.AddLoginAsync(user.Id, stored.Idp, stored.ProviderKey, cancellationToken))
                {
                    LogRefused(logger, "identity_linked_elsewhere");
                    return await FailAsync(stored, SignInTicketOutcome.BindingMismatch, cancellationToken);
                }

                if (!await tickets.ConfirmAsync(stored.Id, cancellationToken))
                {
                    return Failed(SignInTicketOutcome.AlreadyUsed);
                }

                await IdpSession.SignInAsync(HttpContext, signIn, user, IdpSession.AmrExternal, stored.Idp, time.GetUtcNow());
                ClearBinding();
                LogLinked(logger, user.Id);
                return Redirect(LinkCompleteUrl(stored.Idp));

            case SignInTicketOutcome.WrongPassword or SignInTicketOutcome.TooManyPasswords:
                // Counted (and burned at the third) in one statement; the count decides, not the value read above.
                var counted = SignInTicketRules.WrongPasswordCounted(await tickets.RecordWrongPasswordAsync(stored.Id, cancellationToken));
                if (counted == SignInTicketOutcome.WrongPassword)
                {
                    PasswordError = SignInTicketRules.WrongPasswordMessage;
                    return await LinkPageAsync(stored, cancellationToken);
                }

                LogRefused(logger, counted == SignInTicketOutcome.TooManyPasswords ? "too_many_passwords" : "ticket_used");
                return Failed(counted);

            default:
                return await FailAsync(stored, outcome, cancellationToken);
        }
    }

    /// <summary>§4.125 row 1: the ticket is used, <c>tevrin.idp</c> is set, and the authorization request continues.</summary>
    private async Task<IActionResult> SignInAsync(SignInTicket stored, CancellationToken cancellationToken)
    {
        if (!await tickets.UseAsync(stored.Id, cancellationToken))
        {
            return Failed(SignInTicketOutcome.AlreadyUsed);
        }

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null || await users.IsLockedOutAsync(user))
        {
            LogRefused(logger, user is null ? "unknown_user" : "locked_out");
            return Failed(SignInTicketOutcome.BindingMismatch);
        }

        await IdpSession.SignInAsync(HttpContext, signIn, user, IdpSession.AmrExternal, stored.Idp, time.GetUtcNow());
        ClearBinding();
        ReturnUrl = stored.ReturnUrl;
        return AfterSignIn();
    }

    private async Task<IActionResult> LinkPageAsync(SignInTicket stored, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null)
        {
            return await FailAsync(stored, SignInTicketOutcome.BindingMismatch, cancellationToken);
        }

        Email = user.Email ?? string.Empty;
        HostName = await HostNameAsync(stored.Idp, cancellationToken);
        return Page();
    }

    /// <summary>The Error page for <paramref name="outcome"/>, burning a ticket the outcome uses up.</summary>
    private async Task<IActionResult> FailAsync(SignInTicket? stored, SignInTicketOutcome outcome, CancellationToken cancellationToken)
    {
        if (stored is not null && SignInTicketRules.Burns(outcome))
        {
            await tickets.UseAsync(stored.Id, cancellationToken);
        }

        return Failed(outcome);
    }

    private RedirectResult Failed(SignInTicketOutcome outcome) =>
        Redirect("/account/error?reason=" + ErrorModel.ReasonFor(outcome));

    private PageResult TooMany()
    {
        RateLimited(60);
        FormError = TooManyRequests;
        return Page();
    }

    private string? Binding => Request.Cookies[SignInTicketRules.BindingCookieName];

    private void ClearBinding() =>
        Response.Cookies.Delete(SignInTicketRules.BindingCookieName, new CookieOptions { Path = SignInTicketRules.BindingCookiePath });

    /// <summary><c>api</c>'s link completion on the web origin: <c>/api/auth/{host}/link/complete?ticket=…</c>.</summary>
    private string LinkCompleteUrl(string idp) =>
        Links.Home.TrimEnd('/') + "/api/auth/" + SignInTicketRules.HostOf(idp) + "/link/complete?ticket=" + Uri.EscapeDataString(Ticket ?? string.Empty);

    private async Task<string> HostNameAsync(string idp, CancellationToken cancellationToken) =>
        (await providers.FindEnabledAsync(idp, cancellationToken))?.DisplayName
        ?? SignInTicketRules.HostOf(idp) switch
        {
            "github" => "GitHub",
            "gitlab" => "GitLab",
            "bitbucket" => "Bitbucket",
            _ => "your Git host",
        };

    private static SignInTicketState? State(SignInTicket? stored) =>
        stored is null ? null : new SignInTicketState(stored.Purpose, stored.BindingHash, stored.ExpiresAt, stored.UsedAt);

    [LoggerMessage(Level = LogLevel.Information, Message = "A Git-host login was linked to user {UserId} on the Link page")]
    private static partial void LogLinked(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A sign-in ticket was refused ({Reason})")]
    private static partial void LogRefused(ILogger logger, string reason);
}
