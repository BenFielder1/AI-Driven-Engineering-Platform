using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Triggers;
using Tevrin.Engine.Runtime.Security;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.Engine.Runtime.Triggers;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Security;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.Platform.Apps;

/// <summary>FR-498: a webhook as its owner sees it (never a secret).</summary>
public sealed record AppWebhookView(
    Guid Id, string Url, IReadOnlyList<string> Events, bool Paused, int FailureStreak, DateTimeOffset CreatedAt, DateTimeOffset? PreviousSecretExpiresAt);

/// <summary>FR-498: a webhook with its new secret, returned once, when created or rotated.</summary>
public sealed record AppWebhookWithSecret(AppWebhookView Webhook, string Secret);

/// <summary>FR-498: a page of a webhook's deliveries, newest first; <see cref="NextCursor"/> continues it.</summary>
public sealed record AppWebhookDeliveryPage(IReadOnlyList<AppWebhookDelivery> Items, string? NextCursor);

/// <summary>
/// FR-498, §4.114 (1.0.0, M104): an app's webhooks for its owner (the endpoints check the owner). At most 5 per app,
/// counted under the app's row lock. A secret is <c>whsec_</c> + 32 random bytes, stored with Data Protection under its own
/// purpose and returned only when created or rotated; a rotated secret keeps signing for 24 hours
/// (<see cref="PipelineWebhookSignature.RotationOverlap"/>). Resuming a paused webhook clears its failure streak. Each change
/// writes an <see cref="EventTypes.AppWebhookChanged"/> audit event naming the host only.
/// </summary>
public sealed class AppWebhooks(TevrinDbContext db, ISecretProtectors protectors, IOptions<HttpToolOptions> tools, TimeProvider time)
{
    public const int DefaultPageSize = 50;

    public const int MaxPageSize = 200;

    public async Task<IReadOnlyList<AppWebhookView>> ListAsync(Guid appId, CancellationToken cancellationToken) =>
        [.. (await db.AppWebhooks.AsNoTracking().Where(h => h.AppId == appId).OrderBy(h => h.CreatedAt).ThenBy(h => h.Id).ToListAsync(cancellationToken)).Select(View)];

    public async Task<AppWebhookView?> GetAsync(Guid appId, Guid webhookId, CancellationToken cancellationToken) =>
        await db.AppWebhooks.AsNoTracking().FirstOrDefaultAsync(h => h.Id == webhookId && h.AppId == appId, cancellationToken) is { } hook ? View(hook) : null;

    /// <summary>FR-498: 400 <c>VALIDATION</c> for a bad URL or events; 409 <c>LIMIT_EXCEEDED</c> (reason <c>webhooks</c>) past 5.</summary>
    public async Task<Result<AppWebhookWithSecret>> CreateAsync(DeveloperApp app, string? url, IReadOnlyList<string>? events, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        var fields = AppWebhookRules.Validate(url, events, tools.Value.DeniedHosts);
        if (fields.IsFailure)
        {
            return Result.Failure<AppWebhookWithSecret>(fields.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockAppAsync(app.Id, cancellationToken))
        {
            return Result.Failure<AppWebhookWithSecret>(new DomainError(EngineErrorCodes.NotFound, "The app was not found."));
        }

        if (AppWebhookRules.CheckAdd(await db.AppWebhooks.CountAsync(h => h.AppId == app.Id, cancellationToken)) is { } limit)
        {
            return Result.Failure<AppWebhookWithSecret>(limit);
        }

        var secret = PipelineWebhooks.NewSecret();
        var now = time.GetUtcNow();
        var hook = db.AppWebhooks.Add(new AppWebhook
        {
            AppId = app.Id,
            Url = fields.Value.Url,
            SecretEncrypted = Protector.Protect(secret),
            Events = fields.Value.Events,
            CreatedAt = now,
        }).Entity;
        db.AddHostEvent(EventTypes.AppWebhookChanged, new { appId = app.Id, webhookId = hook.Id, change = "created", host = fields.Value.Host, events = hook.Events }, actor, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new AppWebhookWithSecret(View(hook), secret));
    }

    /// <summary>FR-498: changes the URL, the events, or pauses or resumes (resuming clears the failure streak). Fields left
    /// <c>null</c> are kept. 404 for another app's webhook; 400 <c>VALIDATION</c>.</summary>
    public async Task<Result<AppWebhookView>> UpdateAsync(
        DeveloperApp app, Guid webhookId, string? url, IReadOnlyList<string>? events, bool? paused, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAppAsync(app.Id, cancellationToken);
        var hook = await db.AppWebhooks.FirstOrDefaultAsync(h => h.Id == webhookId && h.AppId == app.Id, cancellationToken);
        if (hook is null)
        {
            return Result.Failure<AppWebhookView>(NotFound());
        }

        var fields = AppWebhookRules.Validate(url ?? hook.Url, events ?? hook.Events, tools.Value.DeniedHosts);
        if (fields.IsFailure)
        {
            return Result.Failure<AppWebhookView>(fields.Error!);
        }

        hook.Url = fields.Value.Url;
        hook.Events = fields.Value.Events;
        if (paused is { } pause && pause != hook.Paused)
        {
            hook.Paused = pause;
            hook.FailureStreak = 0;
        }

        db.AddHostEvent(EventTypes.AppWebhookChanged, new { appId = app.Id, webhookId = hook.Id, change = "updated", host = fields.Value.Host, events = hook.Events, paused = hook.Paused }, actor, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(View(hook));
    }

    /// <summary>FR-498: deletes the webhook and its deliveries; <c>false</c> when the app has no such webhook.</summary>
    public async Task<bool> DeleteAsync(DeveloperApp app, Guid webhookId, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var deleted = await db.AppWebhooks.Where(h => h.Id == webhookId && h.AppId == app.Id).ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
        {
            return false;
        }

        db.AddHostEvent(EventTypes.AppWebhookChanged, new { appId = app.Id, webhookId, change = "deleted" }, actor, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>FR-498: a new secret, returned once; the old one keeps signing (as a second <c>v1</c>) for 24 hours. A second
    /// rotation within the overlap ends the oldest secret's.</summary>
    public async Task<Result<AppWebhookWithSecret>> RotateAsync(DeveloperApp app, Guid webhookId, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAppAsync(app.Id, cancellationToken);
        var hook = await db.AppWebhooks.FirstOrDefaultAsync(h => h.Id == webhookId && h.AppId == app.Id, cancellationToken);
        if (hook is null)
        {
            return Result.Failure<AppWebhookWithSecret>(NotFound());
        }

        var secret = PipelineWebhooks.NewSecret();
        var now = time.GetUtcNow();
        hook.PreviousSecretEncrypted = hook.SecretEncrypted;
        hook.PreviousSecretExpiresAt = now + PipelineWebhookSignature.RotationOverlap;
        hook.SecretEncrypted = Protector.Protect(secret);
        db.AddHostEvent(EventTypes.AppWebhookChanged, new { appId = app.Id, webhookId = hook.Id, change = "secret_rotated" }, actor, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new AppWebhookWithSecret(View(hook), secret));
    }

    /// <summary>FR-498: a page of the webhook's deliveries, newest first (delivery ids are UUIDv7); <c>null</c> for another
    /// app's webhook.</summary>
    public async Task<AppWebhookDeliveryPage?> DeliveriesAsync(Guid appId, Guid webhookId, Guid? after, int size, CancellationToken cancellationToken)
    {
        if (!await db.AppWebhooks.AsNoTracking().AnyAsync(h => h.Id == webhookId && h.AppId == appId, cancellationToken))
        {
            return null;
        }

        var query = db.AppWebhookDeliveries.AsNoTracking().Where(d => d.WebhookId == webhookId);
        if (after is { } cursor)
        {
            query = query.Where(d => d.Id.CompareTo(cursor) < 0);
        }

        var rows = await query.OrderByDescending(d => d.Id).Take(size + 1).ToListAsync(cancellationToken);
        var items = rows.Take(size).ToList();
        return new AppWebhookDeliveryPage(items, rows.Count > size ? items[^1].Id.ToString() : null);
    }

    /// <summary>
    /// FR-498, D-1.0.0-64: queues a signed <c>ping</c> delivery. A ping from the last minute refuses another (429
    /// <c>RATE_LIMITED</c>); an older one still pending (waiting to retry) is superseded and fails; and a paused webhook takes none (409 <c>CONFLICT</c>: resume it first); <c>NOT_FOUND</c> for
    /// another app's webhook.
    /// </summary>
    public async Task<Result<AppWebhookDelivery>> TestAsync(Guid appId, Guid webhookId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAppAsync(appId, cancellationToken);
        var hook = await db.AppWebhooks.AsNoTracking().Where(h => h.Id == webhookId && h.AppId == appId).Select(h => new { h.Paused }).FirstOrDefaultAsync(cancellationToken);
        if (hook is null)
        {
            return Result.Failure<AppWebhookDelivery>(NotFound());
        }

        if (hook.Paused)
        {
            return Result.Failure<AppWebhookDelivery>(new DomainError(ErrorCodes.Conflict, "The webhook is paused. Resume it to send a test delivery."));
        }

        var now = time.GetUtcNow();
        var recent = now - AppWebhookRules.PingInterval;
        var pending = db.AppWebhookDeliveries.Where(d => d.WebhookId == webhookId && d.EventType == AppWebhookEvents.Ping && d.Status == AppWebhookDeliveryStatus.Pending);
        if (await pending.AnyAsync(d => d.CreatedAt > recent, cancellationToken))
        {
            return Result.Failure<AppWebhookDelivery>(new DomainError(ErrorCodes.RateLimited, "A test delivery is already on its way. Try again in a minute."));
        }

        // An older ping still waiting to retry is superseded: it fails now, and its queued job finds nothing to do.
        await pending.ExecuteUpdateAsync(
            x => x.SetProperty(d => d.Status, AppWebhookDeliveryStatus.Failed)
                .SetProperty(d => d.NextAttemptAt, (DateTimeOffset?)null)
                .SetProperty(d => d.LastError, "Superseded by a newer test delivery."),
            cancellationToken);
        var delivery = db.AppWebhookDeliveries.Add(new AppWebhookDelivery
        {
            WebhookId = webhookId,
            EventType = AppWebhookEvents.Ping,
            Status = AppWebhookDeliveryStatus.Pending,
            NextAttemptAt = now + AppWebhookRules.QueueLease,
            CreatedAt = now,
        }).Entity;
        db.Jobs.Add(AppWebhookDispatcher.Job(delivery.Id, 0, now));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(delivery);
    }

    private ISecretProtector Protector => protectors.ForPurpose(SecretPurposes.AppWebhookSecret);

    /// <summary>Serialises changes to one app's webhooks (the limit and concurrent edits); <c>false</c> when the app is gone.</summary>
    private async Task<bool> LockAppAsync(Guid appId, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM developer_apps WHERE id = {appId} FOR UPDATE").ToListAsync(cancellationToken)).Count == 1;

    private static DomainError NotFound() => new(EngineErrorCodes.NotFound, "The webhook was not found.");

    private static AppWebhookView View(AppWebhook h) =>
        new(h.Id, h.Url, h.Events, h.Paused, h.FailureStreak, h.CreatedAt, h.PreviousSecretExpiresAt);
}
