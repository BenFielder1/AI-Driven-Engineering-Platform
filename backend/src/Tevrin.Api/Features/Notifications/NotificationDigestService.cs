using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Tevrin.Domain.Notifications;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Notifications;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-591 (1.1.0), §4.142: the daily email digest. Once a day, from 08:00 in the user's time zone (UTC without one), a user
/// with SMTP set up and a verified address gets one email listing their unread notifications whose rule says "digest",
/// since the previous digest (<see cref="NotificationDigestRules"/>). Nothing unread, nothing sent. Each digest is claimed
/// by inserting its <c>notification_deliveries</c> row (key <c>digest:&lt;user&gt;:&lt;local date&gt;</c>, unique with the
/// channel) before sending, so two sweeps (or pods) send it once. A claim still pending an hour later (the sender
/// crashed) is taken over once. A failed digest isn't retried: the next one lists what is still unread. Rules and earlier
/// digests are read per page of users, not per user.
/// </summary>
public sealed partial class NotificationDigestService(
    TevrinDbContext db,
    IEnumerable<INotificationChannelSender> senders,
    IEmailTransport email,
    IOptions<AppOptions> app,
    TimeProvider time,
    ILogger<NotificationDigestService> logger)
{
    /// <summary>Users read per page; a pass pages through every candidate.</summary>
    public const int BatchSize = 500;

    /// <summary>Sends the digests that are due; returns how many were sent.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (!email.IsConfigured)
        {
            return 0;
        }

        var now = time.GetUtcNow();
        var oldest = now - NotificationDigestRules.MaxWindow;
        var sent = 0;
        Guid? after = null;
        while (true)
        {
            // Candidates: users with a verified address and something unread from the last week, in id order.
            var query = from n in db.Notifications.AsNoTracking()
                        join u in db.Users.AsNoTracking() on n.UserId equals u.Id
                        where n.ReadAt == null && n.CreatedAt >= oldest && u.EmailConfirmed && u.Email != null
                        select n.UserId;
            if (after is { } last)
            {
                query = query.Where(id => id.CompareTo(last) > 0);
            }

            var page = await query.Distinct().OrderBy(id => id).Take(BatchSize).ToListAsync(cancellationToken);
            sent += await RunPageAsync(page, now, cancellationToken);
            if (page.Count < BatchSize)
            {
                return sent;
            }

            after = page[^1];
        }
    }

    private async Task<int> RunPageAsync(List<Guid> candidates, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (candidates.Count == 0)
        {
            return 0;
        }

        var users = await db.Users.AsNoTracking()
            .Where(u => candidates.Contains(u.Id) && u.EmailConfirmed && u.Email != null)
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(cancellationToken);
        var zones = await db.UserPreferences.AsNoTracking()
            .Where(p => candidates.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.TimeZone, cancellationToken);
        var rules = await NotificationRuleStore.LoadManyAsync(db, candidates, cancellationToken);
        var channels = users.Select(u => NotificationDispatcher.AccountEmailChannel(u.Id)).ToList();
        var recent = now - NotificationDigestRules.MaxWindow - TimeSpan.FromDays(2);
        var claimed = (await db.NotificationDeliveries.AsNoTracking()
                .Where(d => channels.Contains(d.Channel) && d.NotificationKey.StartsWith(NotificationDigestRules.KeyPrefix) && d.CreatedAt >= recent)
                .Select(d => new { d.Id, d.Channel, d.NotificationKey, d.Status, d.Attempts, d.CreatedAt })
                .ToListAsync(cancellationToken))
            .GroupBy(d => d.Channel)
            .ToDictionary(g => g.Key, g => g.Select(d => new DigestRecord(d.Id, d.NotificationKey, d.Status == NotificationDeliveryStatus.Pending, d.Attempts, d.CreatedAt)).ToList(), StringComparer.Ordinal);
        var sent = 0;
        foreach (var user in users)
        {
            if (NotificationDigestRules.DueDate(now, zones.GetValueOrDefault(user.Id)) is not { } date)
            {
                continue;
            }

            var claim = NotificationDigestRules.Claim(
                NotificationDigestRules.Key(user.Id, date),
                claimed.GetValueOrDefault(NotificationDispatcher.AccountEmailChannel(user.Id)) ?? [],
                now);
            if (claim.Kind != DigestClaimKind.Done
                && await SendDigestAsync(user.Id, user.Email!, date, claim, rules.GetValueOrDefault(user.Id), now, cancellationToken))
            {
                sent++;
            }
        }

        return sent;
    }

    private async Task<bool> SendDigestAsync(
        Guid userId,
        string address,
        DateOnly date,
        DigestClaim claim,
        IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>? rules,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var key = NotificationDigestRules.Key(userId, date);
        var channel = NotificationDispatcher.AccountEmailChannel(userId);
        var since = NotificationDigestRules.Since(now, claim.PreviousAt);
        var unread = await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId && n.ReadAt == null && n.CreatedAt > since)
            .OrderByDescending(n => n.CreatedAt)
            .Select(n => new { n.ProjectId, n.Type, n.Title, n.CreatedAt })
            .Take(NotificationDigestRules.MaxItems * 4)
            .ToListAsync(cancellationToken);
        var wanted = unread
            .Where(n => EnumStrings.TryParse<NotificationType>(n.Type, out var type) && UserNotificationRules.Effective(type, rules).Email == EmailDelivery.Digest)
            .ToList();
        var projectIds = wanted.Where(n => n.ProjectId is not null).Select(n => n.ProjectId!.Value).Distinct().ToList();
        var names = await db.Projects.AsNoTracking()
            .Where(p => projectIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var text = NotificationDigestRules.Compose([.. wanted.Select(n => new DigestItem(n.ProjectId is { } id ? names.GetValueOrDefault(id) : null, n.Title, n.CreatedAt))]);
        if (text is not { } digest)
        {
            return false;
        }

        var delivery = await ClaimAsync(key, channel, claim, now, cancellationToken);
        if (delivery is null)
        {
            return false; // another sweep claimed it
        }

        var result = await SendAsync(new NotificationChannelConfig(userId, NotificationChannelType.Email, address, null, []), delivery, digest, now, cancellationToken);
        await db.NotificationDeliveries.Where(d => d.Id == delivery.Id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(d => d.Status, result.Result == DeliveryAttemptResult.Sent ? NotificationDeliveryStatus.Sent : NotificationDeliveryStatus.Failed)
                    .SetProperty(d => d.SentAt, result.Result == DeliveryAttemptResult.Sent ? time.GetUtcNow() : null)
                    .SetProperty(d => d.LastError, result.Error),
                CancellationToken.None);
        LogDigest(logger, userId, wanted.Count, result.Result);
        return result.Result == DeliveryAttemptResult.Sent;
    }

    /// <summary>Claims the day's digest: inserts its row, or takes over a stale pending claim once (a conditional update),
    /// so two sweeps never both send it. <see langword="null"/> when another sweep has it.</summary>
    private async Task<NotificationDelivery?> ClaimAsync(string key, string channel, DigestClaim claim, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (claim is { Kind: DigestClaimKind.Reclaim, ReclaimId: { } staleId })
        {
            var cutoff = now - NotificationDigestRules.StaleClaimAfter;
            var taken = await db.NotificationDeliveries
                .Where(d => d.Id == staleId && d.Status == NotificationDeliveryStatus.Pending && d.Attempts < NotificationDigestRules.MaxClaims && d.CreatedAt <= cutoff)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, d => d.Attempts + 1), cancellationToken);
            return taken == 0 ? null : new NotificationDelivery { Id = staleId, NotificationKey = key, Channel = channel };
        }

        var delivery = new NotificationDelivery
        {
            NotificationKey = key,
            Channel = channel,
            Status = NotificationDeliveryStatus.Pending,
            Attempts = 1,
            NextAttemptAt = null, // never picked up by the dispatcher's retries
            CreatedAt = now,
        };
        db.NotificationDeliveries.Add(delivery);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return delivery;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return null;
        }
    }

    private async Task<ChannelSendResult> SendAsync(
        NotificationChannelConfig channel, NotificationDelivery delivery, (string Title, string Body) digest, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var sender = senders.FirstOrDefault(s => s.Type == NotificationChannelType.Email);
        if (sender is null)
        {
            return new ChannelSendResult(DeliveryAttemptResult.PermanentFailure, "No email sender.");
        }

        var message = new ChannelMessage(delivery.Id, delivery.NotificationKey, "digest", null, string.Empty, digest.Title, digest.Body, app.Value.Absolute("/notifications"), null, null, now);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(DeliveryPolicy.MaxSendTimeout);
        try
        {
            return await sender.SendAsync(channel, message, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ChannelSendResult(DeliveryAttemptResult.TransientFailure, "The send timed out.");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Notification digest for user {UserId}: {Items} item(s), {Result}.")]
    private static partial void LogDigest(ILogger logger, Guid userId, int items, DeliveryAttemptResult result);
}
