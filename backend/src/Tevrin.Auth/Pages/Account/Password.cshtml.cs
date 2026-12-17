using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Tevrin.Auth.Account;
using Tevrin.Auth.Hardening;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Auth.Pages.Account;

/// <summary>
/// FR-588 (1.1.0), D-1.1.0-21: <c>/account/password</c>, linked from the web app's Settings → Security, so no password
/// reaches the web domain. Needs a <c>tevrin.idp</c> session signed in within 10 minutes (<see cref="PasswordChangeRules"/>):
/// otherwise the person is sent to <c>/account/signin?ReturnUrl=/account/password</c> (a password, or "Continue with …")
/// and comes back. An account with a password gives the current one (a wrong one counts toward lockout); a Git-host
/// account sets a first one. On success (<see cref="PasswordChanges"/>) every other session and token of the account ends,
/// this session is kept (re-issued with the new security stamp), and the page links back to the web app through
/// <c>/api/auth/signin</c>, whose own session ended too. Posts are limited per client IP like sign-ins, and the form
/// carries its antiforgery token. No password is rendered back into the page.
/// </summary>
public sealed class PasswordModel(
    TevrinAccounts accounts,
    PasswordChanges changes,
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    AccountRateLimiter limiter,
    AuthWebLinks links,
    IOptions<IdentityOptions> identity,
    TimeProvider time) : AccountPageModel(links)
{
    public const string Mismatch = "The new passwords don't match.";
    public const string ChangedMessage = "Your password was changed. Every other session was signed out.";
    public const string SetMessage = "Your password was set. Every other session was signed out.";

    /// <summary>Where the web app's Security settings are, after signing the web app in again.</summary>
    public const string WebReturnPath = "/settings/security";

    /// <summary>Never rendered back into the page.</summary>
    [BindProperty]
    public string? CurrentPassword { get; set; }

    /// <summary>Never rendered back into the page.</summary>
    [BindProperty]
    public string? NewPassword { get; set; }

    /// <summary>Never rendered back into the page.</summary>
    [BindProperty]
    public string? ConfirmPassword { get; set; }

    public PasswordChangeMode Mode { get; private set; }

    public string Email { get; private set; } = string.Empty;

    /// <summary>Set after a successful change: the page shows <see cref="ChangedMessage"/> or <see cref="SetMessage"/>.</summary>
    public string? Done { get; private set; }

    public string? FormError { get; private set; }

    public string? CurrentPasswordError { get; private set; }

    public string? NewPasswordError { get; private set; }

    public string? ConfirmPasswordError { get; private set; }

    /// <summary>The web app's Security settings, through <c>api</c>'s sign-in (its session ended with the others).</summary>
    public string BackToSettings => Links.Home.TrimEnd('/') + "/api/auth/signin?returnUrl=" + Uri.EscapeDataString(WebReturnPath);

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await RecentSessionUserAsync();
        if (user is null)
        {
            return Redirect(PasswordChangeRules.SignInAgainUrl());
        }

        await ShowAsync(user);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var user = await RecentSessionUserAsync();
        if (user is null)
        {
            return Redirect(PasswordChangeRules.SignInAgainUrl());
        }

        await ShowAsync(user);
        using var lease = limiter.Acquire(AccountAction.PasswordChange, HttpContext);
        if (!lease.IsAcquired)
        {
            RateLimited(lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? (int)Math.Ceiling(retry.TotalSeconds) : 60);
            FormError = TooManyRequests;
            return Page();
        }

        if (!FieldsAreValid())
        {
            return Page();
        }

        var outcome = await changes.ChangeAsync(user, Mode == PasswordChangeMode.Change ? CurrentPassword : null, NewPassword!, cancellationToken);
        if (!outcome.Succeeded)
        {
            FormError = outcome.LockedOut ? SignInModel.LockedOut : null;
            CurrentPasswordError = outcome.CurrentPasswordError;
            NewPasswordError = outcome.NewPasswordErrors.Count > 0 ? string.Join(' ', outcome.NewPasswordErrors) : null;
            return Page();
        }

        // The security stamp changed, so this session would be refused too: re-issue it, keeping how and when the person
        // signed in (amr, idp, auth_time).
        var session = User;
        var authTime = PasswordChangeRules.AuthTime(session.FindFirstValue(IdpSession.AuthTimeClaim)) ?? time.GetUtcNow();
        await IdpSession.SignInAsync(
            HttpContext,
            signIn,
            user,
            session.FindFirstValue(IdpSession.AmrClaim) ?? IdpSession.AmrPassword,
            session.FindFirstValue(IdpSession.IdpClaim) ?? IdpSession.IdpLocal,
            authTime);
        Done = Mode == PasswordChangeMode.Change ? ChangedMessage : SetMessage;
        return Page();
    }

    private bool FieldsAreValid()
    {
        if (Mode == PasswordChangeMode.Change && string.IsNullOrEmpty(CurrentPassword))
        {
            CurrentPasswordError = "Enter your current password.";
        }
        else if (CurrentPassword is { Length: > TevrinAccounts.MaxPasswordLength })
        {
            CurrentPasswordError = PasswordChanges.WrongCurrentPassword;
        }

        if (string.IsNullOrEmpty(NewPassword))
        {
            NewPasswordError = "Enter a new password.";
        }
        else if (NewPassword.Length > TevrinAccounts.MaxPasswordLength)
        {
            NewPasswordError = $"Use at most {TevrinAccounts.MaxPasswordLength} characters.";
        }
        else if (!string.Equals(NewPassword, ConfirmPassword, StringComparison.Ordinal))
        {
            ConfirmPasswordError = Mismatch;
        }

        return CurrentPasswordError is null && NewPasswordError is null && ConfirmPasswordError is null;
    }

    private async Task ShowAsync(AppUser user)
    {
        Mode = PasswordChangeRules.Mode(await users.HasPasswordAsync(user));
        Email = user.Email ?? string.Empty;
    }

    /// <summary>The session's account when it signed in within 10 minutes and its security stamp still holds.</summary>
    private async Task<AppUser?> RecentSessionUserAsync()
    {
        if (User.Identity?.IsAuthenticated != true
            || PasswordChangeRules.Access(User.FindFirstValue(IdpSession.AuthTimeClaim), time.GetUtcNow()) != PasswordPageAccess.Allowed
            || !Guid.TryParse(User.FindFirstValue(identity.Value.ClaimsIdentity.UserIdClaimType), out var userId))
        {
            return null;
        }

        return await accounts.FindSessionUserAsync(userId, User.FindFirstValue(identity.Value.ClaimsIdentity.SecurityStampClaimType));
    }
}
