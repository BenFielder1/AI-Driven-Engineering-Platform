using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Tevrin.Auth.Account;
using Tevrin.Auth.Hardening;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;

namespace Tevrin.Auth.Pages.Account;

/// <summary>A Git host's "Continue with …" button (FR-537, M109: from <c>sign_in_providers</c>).</summary>
public sealed record SignInProviderButton(string Key, string DisplayName, string StartUrl);

/// <summary>
/// FR-532, FR-533, §7.2: <c>/account/signin</c>. Email and password; a "Continue with …" button per enabled Git host
/// (FR-537, <see cref="ExternalSignInStart"/>); "New to Tevrin? Create an account". A right password sets <c>tevrin.idp</c> (<c>amr=pwd</c>,
/// <c>idp=local</c>) and returns to the authorization request. Wrong credentials and an unknown email get the same
/// "Email or password is incorrect."; a locked account "Too many attempts. Try again in 5 minutes."; more than 5 posts a
/// minute from one IP get 429.
/// </summary>
public sealed class SignInModel(
    TevrinAccounts accounts,
    SignInManager<AppUser> signIn,
    AccountRateLimiter limiter,
    AuthWebLinks links,
    SignInProviderStore providers,
    TimeProvider time) : AccountPageModel(links)
{
    public const string IncorrectCredentials = "Email or password is incorrect.";
    public const string LockedOut = "Too many attempts. Try again in 5 minutes.";

    [BindProperty]
    public string? Email { get; set; }

    /// <summary>Never rendered back into the page.</summary>
    [BindProperty]
    public string? Password { get; set; }

    public string? FormError { get; private set; }

    public string? EmailError { get; private set; }

    public string? PasswordError { get; private set; }

    /// <summary>FR-537 (M109): the enabled Git hosts' buttons, from <c>sign_in_providers</c>.</summary>
    public IReadOnlyList<SignInProviderButton> Providers { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken) => await LoadProvidersAsync(cancellationToken);

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        await LoadProvidersAsync(cancellationToken);
        using var lease = limiter.Acquire(AccountAction.SignIn, HttpContext);
        if (!lease.IsAcquired)
        {
            RateLimited(lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? (int)Math.Ceiling(retry.TotalSeconds) : 60);
            FormError = TooManyRequests;
            return Page();
        }

        EmailError = string.IsNullOrWhiteSpace(Email) ? "Enter your email." : null;
        PasswordError = string.IsNullOrEmpty(Password) ? "Enter your password." : null;
        if (EmailError is not null || PasswordError is not null)
        {
            return Page();
        }

        if (Email!.Length > TevrinAccounts.MaxEmailLength || Password!.Length > TevrinAccounts.MaxPasswordLength)
        {
            FormError = IncorrectCredentials;
            return Page();
        }

        var check = await accounts.CheckPasswordAsync(Email, Password);
        if (check.Status == PasswordCheckStatus.LockedOut)
        {
            FormError = LockedOut;
            return Page();
        }

        if (!check.Succeeded || check.User is not { } user)
        {
            FormError = IncorrectCredentials;
            return Page();
        }

        await IdpSession.SignInAsync(HttpContext, signIn, user, IdpSession.AmrPassword, IdpSession.IdpLocal, time.GetUtcNow());
        return AfterSignIn();
    }

    private async Task LoadProvidersAsync(CancellationToken cancellationToken) =>
        Providers = [.. (await providers.ListEnabledAsync(cancellationToken))
            .Select(p => new SignInProviderButton(p.Key, p.DisplayName, ExternalSignInStart.Link(p.Key, FollowableReturnUrl)))];
}
