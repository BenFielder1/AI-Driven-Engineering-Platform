using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.Platform.Packs;

/// <summary>FR-482, FR-483 (1.0.0, M101): the platform's background job types. Both send one email through
/// <see cref="IEmailTransport"/> and do nothing when SMTP isn't configured.</summary>
public static class PlatformJobTypes
{
    /// <summary>FR-483: create a verification link for an account and email it.</summary>
    public const string EmailVerification = "email_verification";

    /// <summary>FR-482: tell a newly invited address about a private pack, with the listing link.</summary>
    public const string PackInviteNotice = "pack_invite_notice";
}

/// <summary>FR-483: the <see cref="PlatformJobTypes.EmailVerification"/> payload.</summary>
public sealed record EmailVerificationJob(Guid UserId);

/// <summary>FR-482: the <see cref="PlatformJobTypes.PackInviteNotice"/> payload: the pack and the address as stored.</summary>
public sealed record PackInviteNoticeJob(Guid PackId, string Email);

/// <summary>Turns an email transport's answer into the job's outcome: a transient failure is retried with backoff, a
/// permanent one fails the job. Neither touches the request that queued it.</summary>
internal static class EmailJobOutcome
{
    public static void Throw(EmailSendResult result, string? error)
    {
        switch (result)
        {
            case EmailSendResult.TransientFailure:
                throw new JobFailedException(error ?? "SMTP failed.");
            case EmailSendResult.PermanentFailure:
                throw new JobFailedException(error ?? "SMTP refused the message.", transient: false);
            default:
                return;
        }
    }
}

/// <summary>
/// FR-483: creates a verification link for the account and emails it. The token exists only here and in the email (only
/// its hash is stored, so it never sits in the job's payload); a retried job makes a new link. Nothing happens when the
/// account is gone or already verified, or SMTP isn't configured.
/// </summary>
public sealed partial class EmailVerificationJobHandler(
    TevrinDbContext db,
    IEmailTransport email,
    IOptions<AppOptions> app,
    TimeProvider time,
    ILogger<EmailVerificationJobHandler> logger) : IJobHandler
{
    /// <summary>The web page that confirms a link (it posts the token to <c>/api/auth/verify-email/confirm</c>).</summary>
    public const string ConfirmPath = "/verify-email";

    public async Task HandleAsync(JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = TevrinJson.Deserialize<EmailVerificationJob>(job.Payload);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == payload.UserId, cancellationToken);
        if (user is null || user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        if (!email.IsConfigured)
        {
            LogNotConfigured(logger, user.Id);
            return;
        }

        var token = EmailVerificationRules.Format(RandomNumberGenerator.GetBytes(EmailVerificationRules.SecretBytes));
        var now = time.GetUtcNow();
        db.EmailVerificationLinks.Add(new EmailVerificationLink
        {
            UserId = user.Id,
            Email = user.Email,
            TokenHash = EmailVerificationRules.Hash(token),
            ExpiresAt = EmailVerificationRules.ExpiresAt(now),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);

        var link = app.Value.Absolute($"{ConfirmPath}?token={Uri.EscapeDataString(token)}");
        var body = $"""
            Hello {user.Name},

            To confirm that {user.Email} is your email address on Tevrin, open this link within 24 hours:

            {link}

            If you didn't ask for this, you can ignore this email.
            """;
        var (result, error) = await email.SendAsync(new EmailMessage(user.Email, "Verify your email address for Tevrin", body), cancellationToken);
        EmailJobOutcome.Throw(result, error);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "FR-483: no verification email for user {UserId}: SMTP isn't configured")]
    private static partial void LogNotConfigured(ILogger logger, Guid userId);
}

/// <summary>
/// FR-482: tells a newly invited address that a private pack is shared with it, with the listing link. Nothing happens
/// when the address was removed (or the pack deleted) before the job ran, or SMTP isn't configured.
/// </summary>
public sealed class PackInviteNoticeJobHandler(TevrinDbContext db, IEmailTransport email, IOptions<AppOptions> app) : IJobHandler
{
    public async Task HandleAsync(JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = TevrinJson.Deserialize<PackInviteNoticeJob>(job.Payload);
        if (!email.IsConfigured)
        {
            return;
        }

        var pack = await db.Packs.AsNoTracking()
            .Where(p => p.Id == payload.PackId && p.Slug != null)
            .Select(p => new { Slug = p.Slug!, p.Title })
            .FirstOrDefaultAsync(cancellationToken);
        var stillInvited = pack is not null
            && await db.PackInvites.AsNoTracking().AnyAsync(i => i.PackId == payload.PackId && i.Email == payload.Email, cancellationToken);
        if (!stillInvited)
        {
            return;
        }

        var link = app.Value.Absolute($"/marketplace/{Uri.EscapeDataString(pack!.Slug)}");
        var body = $"""
            Hello,

            You've been invited to the pack "{pack.Title}" on Tevrin:

            {link}

            To see it, sign in to Tevrin with {payload.Email} and verify that address on your account page.
            """;
        var (result, error) = await email.SendAsync(new EmailMessage(payload.Email, $"You're invited to {pack.Title} on Tevrin", body), cancellationToken);
        EmailJobOutcome.Throw(result, error);
    }
}
