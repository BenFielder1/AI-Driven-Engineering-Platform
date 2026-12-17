using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OpenIddict.EntityFrameworkCore.Models;
using Tevrin.Domain.Common;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Domain.Accounts;
using Tevrin.Platform.Packs;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Tevrin.Platform.Accounts;

/// <summary>The answer of <see cref="PasswordChanges.ChangeAsync"/>: success, or what to show next to which field.</summary>
public sealed record PasswordChangeOutcome(bool Succeeded, bool LockedOut, string? CurrentPasswordError, IReadOnlyList<string> NewPasswordErrors)
{
    public static PasswordChangeOutcome Success { get; } = new(true, false, null, []);
}

/// <summary>The <c>audit</c> payload's <c>method</c> of <see cref="EventTypes.PasswordChanged"/>.</summary>
public static class PasswordChangeMethods
{
    /// <summary>The current password was given and replaced.</summary>
    public const string Changed = "changed";

    /// <summary>A Git-host account set its first password.</summary>
    public const string Set = "set";
}

/// <summary>
/// FR-588 (1.1.0), D-1.1.0-21: changing a password, or setting a first one, on <c>auth</c>'s <c>/account/password</c> page.
/// With a password, the current one is checked first and a wrong one counts toward the account's lockout (as a sign-in
/// does). The new one passes Identity's validators (<see cref="TevrinIdentity.PasswordRule"/>). In one transaction:
/// the hash and the security stamp change (so every <c>api</c> cookie and every other <c>tevrin.idp</c> session of the
/// account is refused from its next request), every valid OpenIddict token of the account (refresh tokens included) is
/// revoked, the audit event <see cref="EventTypes.PasswordChanged"/> is written, and the notice email is queued for
/// <c>api</c>'s worker (sent only when SMTP is configured). Never logs a password.
/// </summary>
public sealed partial class PasswordChanges(
    UserManager<AppUser> users,
    TevrinAccounts accounts,
    TevrinDbContext db,
    JobEnqueuer jobs,
    TimeProvider time,
    ILogger<PasswordChanges> logger)
{
    public const string WrongCurrentPassword = "Your current password is incorrect.";

    public async Task<PasswordChangeOutcome> ChangeAsync(AppUser user, string? currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(newPassword);
        var mode = PasswordChangeRules.Mode(await users.HasPasswordAsync(user));
        if (mode == PasswordChangeMode.Change)
        {
            if (string.IsNullOrEmpty(currentPassword))
            {
                return new PasswordChangeOutcome(false, false, "Enter your current password.", []);
            }

            var check = await accounts.CheckUserPasswordAsync(user, currentPassword);
            if (check.Status == PasswordCheckStatus.LockedOut)
            {
                return new PasswordChangeOutcome(false, true, null, []);
            }

            if (!check.Succeeded)
            {
                return new PasswordChangeOutcome(false, false, WrongCurrentPassword, []);
            }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = mode == PasswordChangeMode.Change
            ? await users.ChangePasswordAsync(user, currentPassword!, newPassword)
            : await users.AddPasswordAsync(user, newPassword);
        if (!result.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new PasswordChangeOutcome(false, false, null, [.. result.Errors.Select(e => e.Description)]);
        }

        var now = time.GetUtcNow();
        var revoked = await RevokeTokensAsync(user.Id, cancellationToken);
        var method = mode == PasswordChangeMode.Change ? PasswordChangeMethods.Changed : PasswordChangeMethods.Set;
        db.AddHostEvent(EventTypes.PasswordChanged, new { userId = user.Id, method, tokensRevoked = revoked }, user.Id.ToString(), now);
        jobs.Enqueue(PlatformJobTypes.PasswordChangedNotice, new PasswordChangedNoticeJob(user.Id, method), null, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        LogChanged(logger, user.Id, method, revoked);
        return PasswordChangeOutcome.Success;
    }

    /// <summary>Revokes every valid token whose subject is the account (refresh tokens, codes and the rest).</summary>
    private Task<int> RevokeTokensAsync(Guid userId, CancellationToken cancellationToken)
    {
        var subject = userId.ToString();
        return db.Set<OpenIddictEntityFrameworkCoreToken<Guid>>()
            .Where(t => t.Subject == subject && t.Status == Statuses.Valid)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, Statuses.Revoked), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "FR-588: user {UserId}'s password was {Method}; {Revoked} tokens revoked")]
    private static partial void LogChanged(ILogger logger, Guid userId, string method, int revoked);
}

/// <summary>FR-588: the <see cref="PlatformJobTypes.PasswordChangedNotice"/> payload.</summary>
public sealed record PasswordChangedNoticeJob(Guid UserId, string Method);

public static class PasswordChangeServices
{
    /// <summary>
    /// FR-588: what <c>auth</c> needs to change passwords: <see cref="PasswordChanges"/> and the job queue's enqueuer only (the
    /// notice's type is registered so it can be queued; no worker and no handler run here: <c>api</c> sends the email).
    /// </summary>
    public static IServiceCollection AddTevrinPasswordChanges(this IServiceCollection services)
    {
        services.AddScoped<PasswordChanges>();
        services.TryAddSingleton<IJobPayloadSerializer, TevrinJobPayloadSerializer>();
        services.AddSingleton(new JobHandlerRegistration(
            PlatformJobTypes.PasswordChangedNotice, _ => throw new InvalidOperationException("The auth host runs no jobs.")));
        services.TryAddSingleton(sp => new JobTypeRegistry(sp.GetServices<JobHandlerRegistration>()));
        services.TryAddScoped<JobEnqueuer>();
        return services;
    }

    /// <summary>Job payloads in the same JSON as the API's (<see cref="TevrinJson"/>), so <c>api</c>'s worker reads them.</summary>
    private sealed class TevrinJobPayloadSerializer : IJobPayloadSerializer
    {
        public string Serialize(object payload) => TevrinJson.Serialize(payload);
    }
}
