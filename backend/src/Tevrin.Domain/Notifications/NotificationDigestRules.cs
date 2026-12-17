using System.Globalization;
using System.Text;
using Tevrin.Engine.Domain.Triggers;

namespace Tevrin.Domain.Notifications;

/// <summary>A digest already claimed for a user (its <c>notification_deliveries</c> row).</summary>
public sealed record DigestRecord(Guid Id, string Key, bool Pending, int Attempts, DateTimeOffset CreatedAt);

public enum DigestClaimKind
{
    /// <summary>No digest for the day yet: claim it.</summary>
    New,

    /// <summary>The day's claim is stuck pending (the sender crashed): take it over once.</summary>
    Reclaim,

    /// <summary>The day's digest is sent, failed, or being sent.</summary>
    Done,
}

/// <summary>What to do about a user's digest for a day, and when the previous one went out.</summary>
public sealed record DigestClaim(DigestClaimKind Kind, DateTimeOffset? PreviousAt, Guid? ReclaimId);

/// <summary>One unread notification as the digest lists it.</summary>
public sealed record DigestItem(string? ProjectName, string Title, DateTimeOffset CreatedAt);

/// <summary>
/// FR-591 (1.1.0), §4.142: the digest goes out once a day at 08:00 in the user's time zone (UTC when they chose none,
/// FR-590), only with unread items whose rule says "digest". It lists what arrived since the previous digest (at most the
/// last <see cref="MaxWindow"/>), newest first, up to <see cref="MaxItems"/>.
/// </summary>
public static class NotificationDigestRules
{
    public const int SendHour = 8;

    public const int MaxItems = 50;

    /// <summary>How far back the first digest (or one after a long gap) looks.</summary>
    public static readonly TimeSpan FirstWindow = TimeSpan.FromDays(1);

    public static readonly TimeSpan MaxWindow = TimeSpan.FromDays(7);

    public const string KeyPrefix = "digest:";

    /// <summary>The user's local date whose digest is due at <paramref name="now"/>, or <see langword="null"/> before 08:00
    /// local time. An unknown or empty time zone is UTC.</summary>
    public static DateOnly? DueDate(DateTimeOffset now, string? timeZone)
    {
        var zone = !string.IsNullOrWhiteSpace(timeZone) && ScheduleRules.TryZone(timeZone, out var chosen) ? chosen : TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTime(now, zone);
        return local.Hour >= SendHour ? DateOnly.FromDateTime(local.DateTime) : null;
    }

    /// <summary>The idempotency key of a user's digest for a local date: one per user and day.</summary>
    public static string Key(Guid userId, DateOnly date) =>
        $"{KeyPrefix}{userId:D}:{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    /// <summary>A pending claim older than this is taken to be abandoned.</summary>
    public static readonly TimeSpan StaleClaimAfter = TimeSpan.FromHours(1);

    /// <summary>A day's digest is claimed at most this many times (the first claim and one take-over).</summary>
    public const int MaxClaims = 2;

    /// <summary>
    /// Whether the digest of <paramref name="key"/> is to be sent, given the user's recent <paramref name="records"/>: new
    /// when there is none for the day; a take-over when the day's claim is still pending after <see cref="StaleClaimAfter"/>
    /// and was claimed fewer than <see cref="MaxClaims"/> times; otherwise done. The previous digest is the newest other one.
    /// </summary>
    public static DigestClaim Claim(string key, IEnumerable<DigestRecord> records, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(records);
        var ordered = records.OrderByDescending(r => r.CreatedAt).ToList();
        var today = ordered.FirstOrDefault(r => r.Key == key);
        var previous = ordered.FirstOrDefault(r => r.Key != key)?.CreatedAt;
        if (today is null)
        {
            return new DigestClaim(DigestClaimKind.New, previous, null);
        }

        return today.Pending && today.Attempts < MaxClaims && now - today.CreatedAt >= StaleClaimAfter
            ? new DigestClaim(DigestClaimKind.Reclaim, previous, today.Id)
            : new DigestClaim(DigestClaimKind.Done, previous, null);
    }

    /// <summary>The start of the window: after the previous digest, else the last day; never more than a week back.</summary>
    public static DateTimeOffset Since(DateTimeOffset now, DateTimeOffset? previousDigestAt)
    {
        var since = previousDigestAt ?? now - FirstWindow;
        var floor = now - MaxWindow;
        return since < floor ? floor : since;
    }

    /// <summary>The digest email's title and body, or <see langword="null"/> when there is nothing unread to send.</summary>
    public static (string Title, string Body)? Compose(IReadOnlyList<DigestItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            return null;
        }

        var shown = items.OrderByDescending(i => i.CreatedAt).Take(MaxItems).ToList();
        var title = items.Count == 1 ? "Your Tevrin digest: 1 unread notification" : $"Your Tevrin digest: {items.Count} unread notifications";
        var body = new StringBuilder();
        foreach (var item in shown)
        {
            body.Append("- ");
            if (!string.IsNullOrWhiteSpace(item.ProjectName))
            {
                body.Append(item.ProjectName).Append(": ");
            }

            body.Append(item.Title).Append('\n');
        }

        if (items.Count > shown.Count)
        {
            body.Append(CultureInfo.InvariantCulture, $"…and {items.Count - shown.Count} more.\n");
        }

        return (title, body.ToString().TrimEnd('\n'));
    }
}
