using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tevrin.Domain.Access;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;

namespace Tevrin.Platform.Accounts;

/// <summary>
/// FR-1, FR-3, FR-533 (1.0.0): the account rules both hosts share. <c>api</c> (Git-host sign-in, the dev seed, the
/// admin role changes and the testing seam) and <c>auth</c> (the sign-in pages)
/// create accounts and check passwords here, so "the first account becomes Admin", the password policy, lockout and the
/// generic answer to a wrong email or password are the same on both. Signing in (which cookie) stays with each host.
/// </summary>
public sealed partial class TevrinAccounts(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    TevrinDbContext db,
    TimeProvider time,
    ILogger<TevrinAccounts> logger)
{
    /// <summary>Transaction-scoped advisory lock serialising account creation and system-role changes, so
    /// "the first account becomes Admin" (FR-3) and "the last Admin stays" hold under concurrency, across hosts.</summary>
    public const long AccountsLockKey = 0x41_49_44_45_00_01; // the key from 0.1.0, unchanged so every host and replica shares it

    /// <summary>The longest email, name and password a form or request may send (the <c>users</c> columns and Identity's
    /// own limit on what is hashed).</summary>
    public const int MaxEmailLength = 256;

    public const int MaxNameLength = 200;

    public const int MaxPasswordLength = 128;

    private static string? _dummyPasswordHash;

    /// <summary>
    /// Creates an account. Its system role is Admin if it is the first account (FR-3), otherwise User. Inside a caller's
    /// transaction (e.g. a Git sign-in that creates, links and connects at once) it joins it and the caller commits or rolls
    /// back; otherwise it runs in its own.
    /// </summary>
    public async Task<IdentityResult> CreateAsync(AppUser user, string? password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        await LockAccountsAsync(cancellationToken);

        user.SystemRole = SystemRoleRules.ForNewAccount(await db.Users.AnyAsync(cancellationToken));
        user.CreatedAt = time.GetUtcNow();
        var result = password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return result;
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    /// <summary>Takes <see cref="AccountsLockKey"/> for the current transaction.</summary>
    public Task LockAccountsAsync(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({AccountsLockKey})", cancellationToken);

    /// <summary>
    /// FR-1, FR-533: registers an account with a password (trimmed email and name). The answer says whether the email is
    /// taken, or lists the field errors (<see cref="AccountFields.Email"/> or <see cref="AccountFields.Password"/>), or
    /// carries the new user. Writes the same log line on both hosts.
    /// </summary>
    public async Task<RegistrationResult> RegisterAsync(string email, string name, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(name);
        var trimmed = email.Trim();
        var user = new AppUser { Email = trimmed, UserName = trimmed, Name = name.Trim() };
        var result = await CreateAsync(user, password, cancellationToken);
        if (result.Succeeded)
        {
            LogRegistered(logger, user.Id, user.SystemRole);
            return new RegistrationResult(user, EmailTaken: false, new Dictionary<string, string[]>());
        }

        if (result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            return new RegistrationResult(null, EmailTaken: true, new Dictionary<string, string[]>());
        }

        var errors = result.Errors
            .GroupBy(e => e.Code.StartsWith("Password", StringComparison.Ordinal) ? AccountFields.Password : AccountFields.Email)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
        return new RegistrationResult(null, EmailTaken: false, errors);
    }

    /// <summary>
    /// FR-1, FR-533: checks an email and password, counting a failure toward lockout (10 failures lock the account for
    /// 5 minutes). An unknown email costs the same hashing work as a known one, so timing doesn't tell whether it exists.
    /// Never logs the email or the password.
    /// </summary>
    public async Task<PasswordCheck> CheckPasswordAsync(string email, string password)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            _dummyPasswordHash ??= users.PasswordHasher.HashPassword(new AppUser(), Guid.NewGuid().ToString());
            users.PasswordHasher.VerifyHashedPassword(new AppUser(), _dummyPasswordHash, password);
            LogSignInFailed(logger, "unknown_email");
            return new PasswordCheck(PasswordCheckStatus.UnknownEmail, null);
        }

        var result = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            LogSignedIn(logger, user.Id);
            return new PasswordCheck(PasswordCheckStatus.Succeeded, user);
        }

        var status = result.IsLockedOut ? PasswordCheckStatus.LockedOut : PasswordCheckStatus.WrongPassword;
        LogSignInRejected(logger, user.Id, status == PasswordCheckStatus.LockedOut ? "locked_out" : "wrong_password");
        return new PasswordCheck(status, user);
    }

    /// <summary>
    /// FR-537, §4.125: checks <paramref name="user"/>'s password on the Link page, counting a failure toward the account's
    /// normal lockout. Never logs the password.
    /// </summary>
    public async Task<PasswordCheck> CheckUserPasswordAsync(AppUser user, string password)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(password);
        var result = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            LogSignedIn(logger, user.Id);
            return new PasswordCheck(PasswordCheckStatus.Succeeded, user);
        }

        var status = result.IsLockedOut ? PasswordCheckStatus.LockedOut : PasswordCheckStatus.WrongPassword;
        LogSignInRejected(logger, user.Id, status == PasswordCheckStatus.LockedOut ? "locked_out" : "wrong_password");
        return new PasswordCheck(status, user);
    }

    /// <summary>
    /// FR-533, §4.123: whether a session for <paramref name="userId"/> made with <paramref name="securityStamp"/> may
    /// still be used: the account exists, isn't locked out, and its security stamp hasn't changed. Returns the account.
    /// </summary>
    public async Task<AppUser?> FindSessionUserAsync(Guid userId, string? securityStamp)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || await users.IsLockedOutAsync(user))
        {
            return null;
        }

        return securityStamp is not null && string.Equals(user.SecurityStamp, securityStamp, StringComparison.Ordinal) ? user : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} registered with role {SystemRole}")]
    private static partial void LogRegistered(ILogger logger, Guid userId, SystemRole systemRole);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} signed in")]
    private static partial void LogSignedIn(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sign-in failed ({Reason})")]
    private static partial void LogSignInFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sign-in failed for user {UserId} ({Reason})")]
    private static partial void LogSignInRejected(ILogger logger, Guid userId, string reason);
}

/// <summary>The field names of <see cref="RegistrationResult.FieldErrors"/>.</summary>
public static class AccountFields
{
    public const string Email = "email";

    public const string Password = "password";
}

/// <summary>The answer of <see cref="TevrinAccounts.RegisterAsync"/>: the new <see cref="User"/>, or
/// <see cref="EmailTaken"/>, or <see cref="FieldErrors"/>.</summary>
public sealed record RegistrationResult(AppUser? User, bool EmailTaken, IReadOnlyDictionary<string, string[]> FieldErrors);

public enum PasswordCheckStatus
{
    Succeeded,
    UnknownEmail,
    WrongPassword,
    LockedOut,
}

/// <summary>The answer of <see cref="TevrinAccounts.CheckPasswordAsync"/>. <see cref="User"/> is set for a known email
/// (never shown to the caller on a failure).</summary>
public sealed record PasswordCheck(PasswordCheckStatus Status, AppUser? User)
{
    public bool Succeeded => Status == PasswordCheckStatus.Succeeded;
}

/// <summary>Password policy: at least 8 characters with a digit (Identity options) and a letter (this validator).
/// Symbols and mixed case are not required.</summary>
public sealed class LetterPasswordValidator : IPasswordValidator<AppUser>
{
    public const string Code = "PasswordRequiresLetter";

    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password) =>
        Task.FromResult(password is not null && password.Any(char.IsLetter)
            ? IdentityResult.Success
            : IdentityResult.Failed(new IdentityError { Code = Code, Description = "Passwords must contain at least one letter." }));
}

/// <summary>
/// FR-1, FR-533: ASP.NET Identity over the <c>users</c> tables with Tevrin's rules, for both hosts: the email is the
/// user name and unique; a password of 8 or more characters with a letter and a digit; lockout for 5 minutes after 10
/// failures. Registers <see cref="TevrinAccounts"/>. Each host adds its own cookie.
/// </summary>
public static class TevrinIdentity
{
    /// <summary>Failed password checks before the account is locked out.</summary>
    public const int MaxFailedAccessAttempts = 10;

    /// <summary>How long a lockout lasts.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    /// <summary>The rule shown next to the password field.</summary>
    public const string PasswordRule = "At least 8 characters, with a letter and a digit.";

    public static void Configure(IdentityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.User.RequireUniqueEmail = true;
        options.User.AllowedUserNameCharacters = string.Empty; // the user name is the email
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireLowercase = false;
        options.Password.RequiredUniqueChars = 1;
        options.Lockout.MaxFailedAccessAttempts = MaxFailedAccessAttempts;
        options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;
        options.Lockout.AllowedForNewUsers = true;
    }

    /// <summary>Identity on <see cref="TevrinDbContext"/> with the rules above, the sign-in manager and
    /// <see cref="TevrinAccounts"/>.</summary>
    public static IdentityBuilder AddTevrinIdentity(this IServiceCollection services)
    {
        services.AddScoped<TevrinAccounts>();
        return services.AddIdentityCore<AppUser>(Configure)
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<TevrinDbContext>()
            .AddSignInManager()
            .AddPasswordValidator<LetterPasswordValidator>();
    }
}
