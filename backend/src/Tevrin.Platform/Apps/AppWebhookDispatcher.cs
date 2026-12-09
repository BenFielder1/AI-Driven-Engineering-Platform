using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Triggers;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Infrastructure.Security;
using Tevrin.Platform.Domain.Apps;
using Tevrin.Platform.Packs;
using Tevrin.Platform.Runs;

namespace Tevrin.Platform.Apps;

/// <summary>
/// FR-498, §4.114 (1.0.0, M104): sends app webhook deliveries from <c>api</c>, only in jobs (D-1.0.0-64: the sweeper
/// queues retries and never sends). An attempt is claimed with a conditional update on its attempt count (attempts + 1,
/// next attempt pushed past <see cref="AppWebhookRules.ClaimLease"/>), so duplicate jobs (or two pods) never send it twice,
/// and one attempt per webhook is in flight at a time. Each attempt rebuilds the body from ids (§4.114), signs it afresh
/// with every secret still valid, and goes through §4.107's address rules at send time: the host is resolved once, every
/// address must be public (unless <c>Tools:Http:AllowPrivateNetworks</c>), the connection goes to a checked address on port
/// 443, and a redirect is not followed. A 2xx within 10 s is delivered; anything else is retried on §4.114's schedule, then
/// failed. A failed delivery raises the webhook's streak, a delivered one clears it; at 20 the webhook is paused and its
/// owner emailed. Failures are recorded on the delivery, never thrown.
/// </summary>
public sealed partial class AppWebhookDispatcher(
    TevrinDbContext db,
    ISecretProtectors protectors,
    IHostAddressResolver resolver,
    IHttpToolTransport transport,
    IOptions<HttpToolOptions> tools,
    AppRunQueries runs,
    TimeProvider time,
    ILogger<AppWebhookDispatcher> logger)
{
    /// <summary>
    /// The job's attempt: makes attempt <paramref name="attempt"/> + 1 of the delivery when it is still pending at
    /// <paramref name="attempt"/> attempts (a duplicate or stale job finds it moved on and does nothing). At most one attempt
    /// per webhook is in flight (a session advisory lock on the webhook): <see cref="AppWebhookAttemptOutcome.Busy"/> when
    /// another is sending, so the job retries later instead of holding a worker slot.
    /// </summary>
    public async Task<AppWebhookAttemptOutcome> DeliverAsync(Guid deliveryId, int attempt, CancellationToken cancellationToken)
    {
        var delivery = await db.AppWebhookDeliveries.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == deliveryId && d.Status == AppWebhookDeliveryStatus.Pending && d.Attempts == attempt, cancellationToken);
        if (delivery is null)
        {
            return AppWebhookAttemptOutcome.Skipped;
        }

        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var (kind, key) = LockKey(delivery.WebhookId);
            if (!await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_lock({kind}, {key}) AS \"Value\"").SingleAsync(cancellationToken))
            {
                // The job comes back later: keep the sweeper from queuing another job for this attempt meanwhile.
                var leaseEnd = time.GetUtcNow() + AppWebhookRules.QueueLease;
                await db.AppWebhookDeliveries
                    .Where(d => d.Id == delivery.Id && d.Status == AppWebhookDeliveryStatus.Pending && d.Attempts == attempt)
                    .ExecuteUpdateAsync(x => x.SetProperty(d => d.NextAttemptAt, leaseEnd), cancellationToken);
                return AppWebhookAttemptOutcome.Busy;
            }

            try
            {
                return await AttemptAsync(delivery, cancellationToken) ? AppWebhookAttemptOutcome.Attempted : AppWebhookAttemptOutcome.Skipped;
            }
            finally
            {
                await db.Database.SqlQuery<bool>($"SELECT pg_advisory_unlock({kind}, {key}) AS \"Value\"").SingleAsync(CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// The sweeper's retry pass (D-1.0.0-64: it never sends): hands up to <paramref name="max"/> due deliveries, oldest due
    /// first, to the job queue, each leased for <see cref="AppWebhookRules.QueueLease"/> so the next pass doesn't queue it
    /// again; how many were queued.
    /// </summary>
    public async Task<int> QueueDueAsync(int max, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var due = await db.AppWebhookDeliveries.AsNoTracking()
            .Where(d => d.Status == AppWebhookDeliveryStatus.Pending && d.NextAttemptAt != null && d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt)
            .Select(d => new { d.Id, d.Attempts })
            .Take(max)
            .ToListAsync(cancellationToken);
        var queued = 0;
        var leaseEnd = now + AppWebhookRules.QueueLease;
        foreach (var d in due)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var leased = await db.AppWebhookDeliveries
                .Where(x => x.Id == d.Id && x.Status == AppWebhookDeliveryStatus.Pending && x.Attempts == d.Attempts && x.NextAttemptAt != null && x.NextAttemptAt <= now)
                .ExecuteUpdateAsync(x => x.SetProperty(y => y.NextAttemptAt, leaseEnd), cancellationToken);
            if (leased == 0)
            {
                continue;
            }

            db.Jobs.Add(Job(d.Id, d.Attempts, now));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            queued++;
        }

        return queued;
    }

    /// <summary>The job that makes attempt <paramref name="attempts"/> + 1 of a delivery.</summary>
    public static Engine.Domain.Entities.Job Job(Guid deliveryId, int attempts, DateTimeOffset now) => new()
    {
        Type = PlatformJobTypes.AppWebhookDelivery,
        Payload = TevrinJson.Serialize(new AppWebhookDeliveryJob(deliveryId, attempts)),
        RunAfter = now,
        CreatedAt = now,
    };

    /// <summary>The advisory lock key of a webhook: a fixed class id and a hash of its id (a collision only serialises two webhooks).</summary>
    public static (int Kind, int Key) LockKey(Guid webhookId) => (0x7E_B4_00, webhookId.GetHashCode());

    /// <summary>§4.114: deletes deliveries older than 30 days; how many.</summary>
    public Task<int> PruneAsync(CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow() - AppWebhookRules.Retention;
        return db.AppWebhookDeliveries.Where(d => d.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }

    private sealed record Outcome(bool Delivered, int? Status, string? Error, bool Final = false);

    private async Task<bool> AttemptAsync(AppWebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var claimedAt = time.GetUtcNow();
        var leaseEnd = claimedAt + AppWebhookRules.ClaimLease;
        var claimed = await db.AppWebhookDeliveries
            .Where(d => d.Id == delivery.Id && d.Status == AppWebhookDeliveryStatus.Pending && d.Attempts == delivery.Attempts)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Attempts, d => d.Attempts + 1).SetProperty(d => d.NextAttemptAt, leaseEnd), cancellationToken);
        if (claimed == 0)
        {
            return false; // already made by another job
        }

        var attempts = delivery.Attempts + 1;
        Outcome outcome;
        try
        {
            outcome = await SendAsync(delivery, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            outcome = new Outcome(false, null, $"Unexpected {ex.GetType().Name}.");
        }

        var finishedAt = time.GetUtcNow();
        var next = outcome.Final
            ? new AppWebhookAttemptResult(AppWebhookAttemptState.Failed, null)
            : AppWebhookRules.After(outcome.Delivered, attempts, finishedAt);
        var status = (AppWebhookDeliveryStatus)(int)next.State;
        var error = outcome.Error is { Length: > 500 } tooLong ? tooLong[..500] : outcome.Error;
        DateTimeOffset? deliveredAt = outcome.Delivered ? finishedAt : null;
        var code = outcome.Status;
        // Conditional: a ping superseded while this attempt was in flight stays failed (D-1.0.0-64).
        var recorded = await db.AppWebhookDeliveries
            .Where(d => d.Id == delivery.Id && d.Status == AppWebhookDeliveryStatus.Pending)
            .ExecuteUpdateAsync(
                s => s.SetProperty(d => d.Status, status)
                    .SetProperty(d => d.NextAttemptAt, next.NextAttemptAt)
                    .SetProperty(d => d.LastStatusCode, d => code ?? d.LastStatusCode)
                    .SetProperty(d => d.LastError, error)
                    .SetProperty(d => d.DeliveredAt, deliveredAt),
                CancellationToken.None);
        LogAttempt(logger, delivery.Id, delivery.WebhookId, delivery.EventType, attempts, status, outcome.Status, error);
        if (recorded == 1 && delivery.EventType != AppWebhookEvents.Ping && status != AppWebhookDeliveryStatus.Pending)
        {
            await RecordStreakAsync(delivery.WebhookId, status == AppWebhookDeliveryStatus.Delivered, finishedAt);
        }

        return true;
    }

    /// <summary>One signed POST to the webhook's URL, after §4.107's address check.</summary>
    private async Task<Outcome> SendAsync(AppWebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var hook = await db.AppWebhooks.AsNoTracking().FirstOrDefaultAsync(h => h.Id == delivery.WebhookId, cancellationToken);
        if (hook is null)
        {
            return new Outcome(false, null, "The webhook was deleted.", Final: true);
        }

        if (hook.Paused && delivery.EventType != AppWebhookEvents.Ping)
        {
            return new Outcome(false, null, "The webhook is paused.", Final: true);
        }

        var message = await MessageAsync(hook.AppId, delivery, cancellationToken);
        if (message is null)
        {
            return new Outcome(false, null, "The run no longer exists.", Final: true);
        }

        var now = time.GetUtcNow();
        if (Secrets(hook, now) is not { Count: > 0 } secrets)
        {
            return new Outcome(false, null, "The webhook's signing secret can't be read; rotate it.", Final: true);
        }

        var (url, problem) = HttpToolRules.ParseUrl(hook.Url);
        if (url is null)
        {
            return new Outcome(false, null, problem, Final: true);
        }

        var (addresses, blocked, unreachable) = await HttpAddressCheck.CheckAsync(resolver, tools.Value, time, url.Host, url.LiteralAddress, cancellationToken);
        if (addresses is null)
        {
            return new Outcome(false, null, blocked ?? unreachable);
        }

        var body = AppWebhookRules.Body(message);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(hook.Url)) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Headers.UserAgent.ParseAdd("tevrin-webhooks");
        request.Headers.Add(PipelineWebhookSignature.SignatureHeader, AppWebhookRules.Signature(secrets, now.ToUnixTimeSeconds(), body));
        request.Headers.Add(PipelineWebhookSignature.DeliveryHeader, delivery.Id.ToString("D"));
        request.Headers.Add(AppWebhookRules.EventHeader, delivery.EventType);
        using var timeout = new CancellationTokenSource(AppWebhookRules.AttemptTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var response = await transport.SendAsync(request, addresses, AppWebhookRules.MaxResponseBytes, linked.Token);
            return AppWebhookRules.IsSuccess(response.Status)
                ? new Outcome(true, response.Status, null)
                : new Outcome(false, response.Status, $"{url.Host} answered HTTP {response.Status.ToString(CultureInfo.InvariantCulture)}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new Outcome(false, null, $"{url.Host} didn't answer within 10 seconds.");
        }
        catch (HttpRequestException ex)
        {
            return new Outcome(false, null, $"{url.Host}: {ex.HttpRequestError}.");
        }
    }

    /// <summary>The body's facts: the app, and for a run event the run (as the consumer API names it) and gate.</summary>
    private async Task<AppWebhookMessage?> MessageAsync(Guid appId, AppWebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var clientId = await db.DeveloperApps.AsNoTracking().Where(a => a.Id == appId).Select(a => a.ClientId).FirstOrDefaultAsync(cancellationToken);
        if (clientId is null)
        {
            return null;
        }

        if (delivery.RunId is not { } runId)
        {
            return new AppWebhookMessage(delivery.Id, delivery.EventType, delivery.CreatedAt, appId, clientId, null, null);
        }

        if (await runs.FindAsync(appId, runId, cancellationToken) is not { } run)
        {
            return null;
        }

        AppWebhookGateRef? gate = null;
        if (delivery.GateId is { } gateId)
        {
            var type = await db.ApprovalGates.AsNoTracking().Where(g => g.Id == gateId).Select(g => g.Type).FirstOrDefaultAsync(cancellationToken);
            if (type is null)
            {
                return null;
            }

            gate = new AppWebhookGateRef(gateId, type, delivery.Stage);
        }

        var runRef = new AppWebhookRunRef(run.Id, run.Slug, run.Version, run.PipelineId, delivery.RunStatus ?? Engine.Domain.Common.EnumStrings.ToWire(run.Status), run.Subject);
        return new AppWebhookMessage(delivery.Id, delivery.EventType, delivery.CreatedAt, appId, clientId, runRef, gate);
    }

    /// <summary>The secrets that sign now: the current one, and the previous one during its overlap.</summary>
    private List<string>? Secrets(AppWebhook hook, DateTimeOffset now)
    {
        var protector = protectors.ForPurpose(SecretPurposes.AppWebhookSecret);
        if (!protector.TryUnprotect(hook.SecretEncrypted, out var current))
        {
            return null;
        }

        string? previous = null;
        if (hook.PreviousSecretEncrypted is { } stored && protector.TryUnprotect(stored, out var plain))
        {
            previous = plain;
        }

        return [.. PipelineWebhookSignature.AcceptedSecrets(current, previous, hook.PreviousSecretExpiresAt, now)];
    }

    /// <summary>§4.114: a delivered delivery clears the streak; a failed one raises it, and the 20th in a row pauses the
    /// webhook (once: the update is conditional), with an audit event and an email to the app's owner.</summary>
    private async Task RecordStreakAsync(Guid webhookId, bool delivered, DateTimeOffset now)
    {
        if (delivered)
        {
            await db.AppWebhooks.Where(h => h.Id == webhookId && h.FailureStreak != 0)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.FailureStreak, 0), CancellationToken.None);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        await db.AppWebhooks.Where(h => h.Id == webhookId)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.FailureStreak, h => h.FailureStreak + 1), CancellationToken.None);
        var hook = await db.AppWebhooks.AsNoTracking()
            .Where(h => h.Id == webhookId)
            .Select(h => new { h.AppId, h.FailureStreak, h.Paused })
            .FirstOrDefaultAsync(CancellationToken.None);
        if (hook is not null && !hook.Paused && AppWebhookRules.ShouldPause(hook.FailureStreak)
            && await db.AppWebhooks.Where(h => h.Id == webhookId && !h.Paused)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.Paused, true), CancellationToken.None) == 1)
        {
            db.AddHostEvent(EventTypes.AppWebhookChanged, new { appId = hook.AppId, webhookId, change = "paused", failureStreak = hook.FailureStreak }, SystemActor.Name, now);
            db.Jobs.Add(new Engine.Domain.Entities.Job
            {
                Type = PlatformJobTypes.AppWebhookPausedNotice,
                Payload = TevrinJson.Serialize(new AppWebhookPausedNoticeJob(webhookId)),
                RunAfter = now,
                CreatedAt = now,
            });
            await db.SaveChangesAsync(CancellationToken.None);
            LogPaused(logger, webhookId, hook.AppId, hook.FailureStreak);
        }

        await transaction.CommitAsync(CancellationToken.None);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "App webhook delivery {DeliveryId} (webhook {WebhookId}, {EventType}): attempt {Attempt} → {Status} (HTTP {HttpStatus}) {Error}")]
    private static partial void LogAttempt(ILogger logger, Guid deliveryId, Guid webhookId, string eventType, int attempt, AppWebhookDeliveryStatus status, int? httpStatus, string? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "App webhook {WebhookId} of app {AppId} paused after {FailureStreak} failed deliveries in a row")]
    private static partial void LogPaused(ILogger logger, Guid webhookId, Guid appId, int failureStreak);
}

/// <summary>FR-498: the <see cref="PlatformJobTypes.AppWebhookPausedNotice"/> payload.</summary>
public sealed record AppWebhookPausedNoticeJob(Guid WebhookId);

/// <summary>What <see cref="AppWebhookDispatcher.DeliverAsync"/> did.</summary>
public enum AppWebhookAttemptOutcome
{
    /// <summary>The attempt was made (and recorded).</summary>
    Attempted,

    /// <summary>The delivery had moved on (sent, failed, or this attempt already made): nothing to do.</summary>
    Skipped,

    /// <summary>Another attempt of the same webhook is in flight; try again shortly.</summary>
    Busy,
}

/// <summary>FR-498: makes one attempt of a delivery (its first, or a retry the sweeper queued); deferred while another
/// attempt of the same webhook is in flight.</summary>
public sealed class AppWebhookDeliveryJobHandler(AppWebhookDispatcher dispatcher, TimeProvider time) : IJobHandler
{
    public async Task HandleAsync(JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = TevrinJson.Deserialize<AppWebhookDeliveryJob>(job.Payload);
        if (await dispatcher.DeliverAsync(payload.DeliveryId, payload.Attempt, cancellationToken) == AppWebhookAttemptOutcome.Busy)
        {
            throw new JobDeferredException("Another delivery of this webhook is being sent.", time.GetUtcNow() + AppWebhookRules.BusyRetry);
        }
    }
}

/// <summary>
/// FR-498, §4.114: emails the app's owner that a webhook was paused after 20 failed deliveries, with the Webhooks page link.
/// Nothing happens when the webhook was resumed or deleted meanwhile, the owner has no email, or SMTP isn't configured.
/// </summary>
public sealed class AppWebhookPausedNoticeJobHandler(TevrinDbContext db, IEmailTransport email, IOptions<AppOptions> app) : IJobHandler
{
    public async Task HandleAsync(JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = TevrinJson.Deserialize<AppWebhookPausedNoticeJob>(job.Payload);
        if (!email.IsConfigured)
        {
            return;
        }

        var notice = await (
            from h in db.AppWebhooks.AsNoTracking()
            where h.Id == payload.WebhookId && h.Paused
            join a in db.DeveloperApps.AsNoTracking() on h.AppId equals a.Id
            join u in db.Users.AsNoTracking() on a.OwnerUserId equals u.Id
            select new { h.Url, a.Id, a.Name, u.Email })
            .FirstOrDefaultAsync(cancellationToken);
        if (notice is null || string.IsNullOrWhiteSpace(notice.Email))
        {
            return;
        }

        var host = Uri.TryCreate(notice.Url, UriKind.Absolute, out var uri) ? uri.Host : "its URL";
        var link = app.Value.Absolute($"/apps/{notice.Id:D}/webhooks");
        var body = $"""
            Hello,

            A webhook of your app "{notice.Name}" on Tevrin was paused: its last {AppWebhookRules.PauseAfterFailures} deliveries to {host} failed.
            It gets no new events until you resume it on the app's Webhooks page:

            {link}
            """;
        var (result, error) = await email.SendAsync(new EmailMessage(notice.Email, $"Webhook paused for {notice.Name} on Tevrin", body), cancellationToken);
        EmailJobOutcome.Throw(result, error);
    }
}
