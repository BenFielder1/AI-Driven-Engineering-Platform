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

    /// <summary>FR-498: send one app webhook delivery (its first attempt).</summary>
    public const string AppWebhookDelivery = "app_webhook_delivery";

    /// <summary>FR-498, §4.114: tell an app's owner that one of its webhooks was paused after 20 failed deliveries.</summary>
    public const string AppWebhookPausedNotice = "app_webhook_paused_notice";

    /// <summary>FR-588 (1.1.0): tell an account that its password was changed or first set (queued by <c>auth</c>).</summary>
    public const string PasswordChangedNotice = "password_changed_notice";
}

/// <summary>
/// FR-483 (section <c>Auth:EmailVerification</c>): at most <see cref="MaxPerDay"/> verification emails per account in any
/// 24 hours (env <c>Auth__EmailVerification__MaxPerDay</c>), so the instance's email can't be used to flood an address.
/// </summary>
public sealed class EmailVerificationOptions
{
    public const string SectionName = "Auth:EmailVerification";

    public int MaxPerDay { get; set; } = 5;

    /// <summary>The verification links the account was sent in the 24 hours before <paramref name="now"/>.</summary>
    public static Task<int> SentTodayAsync(TevrinDbContext db, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var since = now.AddDays(-1);
        return db.EmailVerificationLinks.CountAsync(l => l.UserId == userId && l.CreatedAt > since, cancellationToken);
    }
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
/// its hash is stored, so it never sits in the job's payload); a retried job makes a new link. The link is written before
/// the email is sent and committed after it, with every earlier unused link of the account expired, so only the newest
/// one works; a failed send rolls its link back and counts toward no cap. Nothing happens when the account is gone or already
/// verified, SMTP isn't configured, or the account reached its daily cap (<see cref="EmailVerificationOptions"/>).
/// The token travels in the link's fragment (<c>/verify-email#token=…</c>), which browsers never send to a server, so it
/// can't reach a request log, a Referer or a sign-in redirect.
/// </summary>
public sealed partial class EmailVerificationJobHandler(
    TevrinDbContext db,
    IEmailTransport email,
    IOptions<AppOptions> app,
    IOptions<EmailVerificationOptions> options,
    TimeProvider time,
    ILogger<EmailVerificationJobHandler> logger) : IJobHandler
{
    /// <summary>The web page that confirms a link: it reads the token from <c>location.hash</c> and posts it to
    /// <c>/api/auth/verify-email/confirm</c>.</summary>
    public const string ConfirmPath = "/verify-email";

    /// <summary>The per-account advisory lock's key prefix (hashed with the user id).</summary>
    private const string LockPrefix = "tevrin:email-verification:";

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

        // One job per account at a time (a per-user advisory lock held to the end), so two jobs can't both pass the cap and
        // send. The new link is written (flushed, not committed) before the email goes out, so the emailed link always
        // exists once the transaction commits; the earlier links expire, and everything commits, only after the send
        // succeeds. A failed send rolls the new link back: it counts toward no cap and the earlier link keeps working.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({LockPrefix + user.Id.ToString("N")}, 0))", cancellationToken);
        var now = time.GetUtcNow();
        if (await EmailVerificationOptions.SentTodayAsync(db, user.Id, now, cancellationToken) >= options.Value.MaxPerDay)
        {
            LogCapped(logger, user.Id);
            return;
        }

        var token = EmailVerificationRules.Format(RandomNumberGenerator.GetBytes(EmailVerificationRules.SecretBytes));
        var created = new EmailVerificationLink
        {
            UserId = user.Id,
            Email = user.Email,
            TokenHash = EmailVerificationRules.Hash(token),
            ExpiresAt = EmailVerificationRules.ExpiresAt(now),
            CreatedAt = now,
        };
        db.EmailVerificationLinks.Add(created);
        await db.SaveChangesAsync(cancellationToken);

        var link = app.Value.Absolute($"{ConfirmPath}#token={token}");
        var body = $"""
            Hello {user.Name},

            To confirm that {user.Email} is your email address on Tevrin, open this link within 24 hours:

            {link}

            If you didn't ask for this, you can ignore this email.
            """;
        var (result, error) = await email.SendAsync(new EmailMessage(user.Email, "Verify your email address for Tevrin", body), cancellationToken);
        if (result != EmailSendResult.Sent)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            EmailJobOutcome.Throw(result, error);
            return;
        }

        // The email is out, so finish without the job's token: cancelling now would roll back the link it carries.
        await db.EmailVerificationLinks
            .Where(l => l.UserId == user.Id && l.Id != created.Id && l.UsedAt == null && l.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.ExpiresAt, now), CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "FR-483: no verification email for user {UserId}: SMTP isn't configured")]
    private static partial void LogNotConfigured(ILogger logger, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "FR-483: no verification email for user {UserId}: the daily cap is reached")]
    private static partial void LogCapped(ILogger logger, Guid userId);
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

/// <summary>
/// FR-588 (1.1.0): tells an account that its password was changed (or first set) and that its other sessions were signed
/// out, so a change the owner didn't make is noticed. Queued by <c>auth</c>, sent by <c>api</c>'s worker; nothing happens
/// when SMTP isn't configured or the account is gone. The email holds no link and no password. Tevrin has no
/// forgot-password flow (and changing the password needs the current one), so if the change wasn't the owner's, the email
/// sends them to the instance's admin.
/// </summary>
public sealed class PasswordChangedNoticeJobHandler(TevrinDbContext db, IEmailTransport email) : IJobHandler
{
    public async Task HandleAsync(JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = TevrinJson.Deserialize<Accounts.PasswordChangedNoticeJob>(job.Payload);
        if (!email.IsConfigured)
        {
            return;
        }

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == payload.UserId)
            .Select(u => new { u.Email, u.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        var what = payload.Method == Accounts.PasswordChangeMethods.Set ? "A password was set for" : "The password was changed for";
        var body = $"""
            Hello {user.Name},

            {what} your Tevrin account ({user.Email}). Every other session of the account was signed out.

            If this wasn't you, contact the admin of your Tevrin instance straight away: someone else may have your account,
            and there is no self-service password reset.
            """;
        var (result, error) = await email.SendAsync(new EmailMessage(user.Email, "Your Tevrin password was changed", body), cancellationToken);
        EmailJobOutcome.Throw(result, error);
    }
}
