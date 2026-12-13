using System.ComponentModel.DataAnnotations;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Tevrin.Auth.Account;
using Tevrin.Auth.Hardening;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;

namespace Tevrin.Auth.Pages.Account;

/// <summary>
/// FR-532, FR-533, §7.2: <c>/account/register</c>. Email, name and password (the rule shown). The first account becomes
/// Admin (FR-3, under the advisory lock, <see cref="TevrinAccounts"/>). A new account is signed in to <c>tevrin.idp</c>
/// (<c>amr=pwd</c>, <c>idp=local</c>) and returns to the authorization request. More than 5 posts a minute from one IP
/// get 429.
/// </summary>
public sealed class RegisterModel(
    TevrinAccounts accounts,
    SignInManager<AppUser> signIn,
    AccountRateLimiter limiter,
    AuthWebLinks links,
    TimeProvider time) : AccountPageModel(links)
{
    public const string EmailTaken = "An account with this email already exists.";

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>Never rendered back into the page.</summary>
    [BindProperty]
    public string? Password { get; set; }

    public string? FormError { get; private set; }

    /// <summary>The email is taken: the page offers "Sign in instead."</summary>
    public bool EmailIsTaken { get; private set; }

    public string? EmailError { get; private set; }

    public string? NameError { get; private set; }

    public string? PasswordError { get; private set; }

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        using var lease = limiter.Acquire(AccountAction.Register, HttpContext);
        if (!lease.IsAcquired)
        {
            RateLimited(lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? (int)Math.Ceiling(retry.TotalSeconds) : 60);
            FormError = TooManyRequests;
            return Page();
        }

        EmailError = string.IsNullOrWhiteSpace(Email) ? "Enter your email."
            : Email.Trim().Length > TevrinAccounts.MaxEmailLength || !new EmailAddressAttribute().IsValid(Email.Trim()) ? "Enter a valid email address."
            : null;
        NameError = string.IsNullOrWhiteSpace(Name) ? "Enter your name."
            : Name.Trim().Length > TevrinAccounts.MaxNameLength ? $"Use {TevrinAccounts.MaxNameLength} characters or fewer."
            : null;
        PasswordError = string.IsNullOrEmpty(Password) ? "Enter a password."
            : Password.Length > TevrinAccounts.MaxPasswordLength ? $"Use {TevrinAccounts.MaxPasswordLength} characters or fewer."
            : null;
        if (EmailError is not null || NameError is not null || PasswordError is not null)
        {
            return Page();
        }

        var result = await accounts.RegisterAsync(Email!, Name!, Password!, cancellationToken);
        if (result.User is not { } user)
        {
            if (result.EmailTaken)
            {
                EmailIsTaken = true;
                return Page();
            }

            PasswordError = result.FieldErrors.ContainsKey(AccountFields.Password) ? TevrinIdentity.PasswordRule : null;
            EmailError = result.FieldErrors.ContainsKey(AccountFields.Email) ? "Enter a valid email address." : null;
            return Page();
        }

        await IdpSession.SignInAsync(HttpContext, signIn, user, IdpSession.AmrPassword, IdpSession.IdpLocal, time.GetUtcNow());
        return AfterSignIn();
    }
}
