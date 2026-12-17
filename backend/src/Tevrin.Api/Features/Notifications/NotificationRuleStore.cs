using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Notifications;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Notifications;

/// <summary>FR-591 (1.1.0): reads and replaces users' stored notification rules (the choices that differ from §4.142's
/// defaults; <see cref="UserNotificationRules"/> decides).</summary>
public static class NotificationRuleStore
{
    public static async Task<Dictionary<NotificationRuleEvent, RuleChoice>> LoadAsync(TevrinDbContext db, Guid userId, CancellationToken cancellationToken) =>
        (await LoadManyAsync(db, [userId], cancellationToken)).GetValueOrDefault(userId) ?? [];

    /// <summary>The stored rules of each of <paramref name="userIds"/> that has any.</summary>
    public static async Task<Dictionary<Guid, Dictionary<NotificationRuleEvent, RuleChoice>>> LoadManyAsync(
        TevrinDbContext db, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return [];
        }

        var rows = await db.UserNotificationRules.AsNoTracking()
            .Where(r => userIds.Contains(r.UserId))
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => g.ToDictionary(r => r.Event, r => new RuleChoice(r.InApp, r.Email)));
    }

    /// <summary>
    /// Replaces the user's stored rules with <paramref name="rules"/> in one transaction. The user's row is locked first,
    /// so two concurrent saves of the same user run one after the other (last writer wins).
    /// </summary>
    public static async Task ReplaceAsync(
        TevrinDbContext db, Guid userId, IReadOnlyDictionary<NotificationRuleEvent, RuleChoice> rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(rules);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockUserAsync(db, userId, cancellationToken);
        await db.UserNotificationRules.Where(r => r.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        db.UserNotificationRules.AddRange(rules.Select(kv => new UserNotificationRule
        {
            UserId = userId,
            Event = kv.Key,
            InApp = kv.Value.InApp,
            Email = kv.Value.Email,
        }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Locks the user's row until the transaction ends (rules replacement, the personal channel limit).</summary>
    public static Task LockUserAsync(TevrinDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Database.ExecuteSqlAsync($"SELECT 1 FROM users WHERE id = {userId} FOR UPDATE", cancellationToken);
    }
}
