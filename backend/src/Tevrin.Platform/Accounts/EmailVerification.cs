using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Domain.Accounts;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Accounts;

/// <summary>
/// FR-483 (1.0.0, M101): verifying an account's email, which private invites need (§4.108). Signing in through GitHub,
/// GitLab or Bitbucket verifies it (as before); otherwise the account asks for a link (needs SMTP: the email goes out from
/// a background job, <see cref="EmailVerificationJobHandler"/>) and confirms it, or an admin marks it verified. The link
/// rules are <see cref="EmailVerificationRules"/>.
/// </summary>
public sealed class EmailVerification(
    TevrinDbContext db, JobEnqueuer jobs, IEmailTransport email, IOptions<EmailVerificationOptions> options, TimeProvider time)
{
    /// <summary>Whether links can be sent here (SMTP is configured).</summary>
    public bool CanSendLinks => email.IsConfigured;

    /// <summary>
    /// FR-483: queues a verification email to the signed-in account's address. 409 <c>CONFLICT</c> when it is already
    /// verified or SMTP isn't configured (the Account page then offers the other ways); 429 <c>RATE_LIMITED</c> once the
    /// account was sent <see cref="EmailVerificationOptions.MaxPerDay"/> links in 24 hours. Links are never re-sent: only
    /// their hash is stored, so each email carries a new one and the earlier ones expire (the job does that).
    /// </summary>
    public async Task<Result> RequestAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.EmailConfirmed, u.Email }).FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return Result.Failure(new DomainError(ErrorCodes.Unauthenticated, "Sign in to continue."));
        }

        if (user.EmailConfirmed)
        {
            return Result.Failure(new DomainError(ErrorCodes.Conflict, "Your email address is already verified."));
        }

        if (!email.IsConfigured || string.IsNullOrWhiteSpace(user.Email))
        {
            return Result.Failure(new DomainError(
                ErrorCodes.Conflict,
                "This Tevrin can't send email. Sign in with GitHub, GitLab or Bitbucket, or ask an admin to verify your address."));
        }

        if (await EmailVerificationOptions.SentTodayAsync(db, userId, time.GetUtcNow(), cancellationToken) >= options.Value.MaxPerDay)
        {
            return Result.Failure(new DomainError(
                ErrorCodes.RateLimited, $"You can ask for at most {options.Value.MaxPerDay} verification emails a day. Use the latest one, or try again tomorrow."));
        }

        await jobs.EnqueueAsync(PlatformJobTypes.EmailVerification, new EmailVerificationJob(userId), null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// FR-483: confirms a link's token (anonymous: the token is the credential). 404 <c>NOT_FOUND</c> for an unknown token;
    /// 410 <c>LINK_USED</c> once used; 410 <c>LINK_EXPIRED</c> after 24 hours or when the account's email changed since.
    /// Two confirms of one link can't both succeed (the use is a conditional update). 409 <c>CONFLICT</c>, with the link
    /// still unused, when the account is saved concurrently.
    /// </summary>
    public async Task<Result> ConfirmAsync(string? token, CancellationToken cancellationToken)
    {
        if (!EmailVerificationRules.IsWellFormed(token))
        {
            return Result.Failure(NotFound());
        }

        var hash = EmailVerificationRules.Hash(token!);
        var link = await db.EmailVerificationLinks.AsNoTracking().FirstOrDefaultAsync(l => l.TokenHash == hash, cancellationToken);
        var user = link is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == link.UserId, cancellationToken);
        if (link is null || user is null)
        {
            return Result.Failure(NotFound());
        }

        var now = time.GetUtcNow();
        if (EmailVerificationRules.Check(link.ExpiresAt, link.UsedAt, link.Email, user.Email, now) is { } refused)
        {
            return Result.Failure(refused);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var claimed = await db.EmailVerificationLinks
            .Where(l => l.Id == link.Id && l.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsedAt, now), cancellationToken);
        if (claimed == 0)
        {
            return Result.Failure(EmailVerificationRules.Check(link.ExpiresAt, now, link.Email, user.Email, now)!);
        }

        Verify(user, EmailVerificationMethods.Link, user.Id.ToString(), now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The account changed at the same moment: roll back, so the link isn't used up, and let the user try again.
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure(new DomainError(ErrorCodes.Conflict, "Your account changed at the same moment. Open the link again."));
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>FR-483: an admin marks an account's email verified. 404 <c>NOT_FOUND</c> for an unknown user; repeating it
    /// changes nothing.</summary>
    public async Task<Result<AppUser>> MarkVerifiedAsync(Guid userId, string actor, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Failure<AppUser>(new DomainError(ErrorCodes.NotFound, "The user was not found."));
        }

        if (!user.EmailConfirmed)
        {
            Verify(user, EmailVerificationMethods.Admin, actor, time.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result.Success(user);
    }

    private void Verify(AppUser user, string method, string actor, DateTimeOffset now)
    {
        if (user.EmailConfirmed)
        {
            return;
        }

        user.EmailConfirmed = true;
        db.AddEvent(EventTypes.EmailVerified, null, new { userId = user.Id, method }, actor, now);
    }

    private static DomainError NotFound() => new(ErrorCodes.NotFound, "This verification link isn't valid.");
}
