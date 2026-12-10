using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Triggers;

namespace Tevrin.Platform.Domain.Apps;

/// <summary>
/// FR-498, §4.114 (1.0.0, M104): the events an app webhook may receive, and which change of a run or gate in an app's
/// workspace is which event. Pure.
/// </summary>
public static class AppWebhookEvents
{
    public const string RunStarted = "run.started";
    public const string RunCompleted = "run.completed";
    public const string RunFailed = "run.failed";
    public const string RunCancelled = "run.cancelled";
    public const string RunVetoed = "run.vetoed";
    public const string GatePending = "gate.pending";
    public const string GateDecided = "gate.decided";
    public const string InputRequired = "input.required";

    /// <summary>An owner's test delivery (M104; not a §4.114 event, so a webhook never subscribes to it).</summary>
    public const string Ping = "ping";

    /// <summary>§4.114's events, in its order.</summary>
    public static IReadOnlyList<string> All { get; } =
        [RunStarted, RunCompleted, RunFailed, RunCancelled, RunVetoed, GatePending, GateDecided, InputRequired];

    /// <summary>
    /// The event of a run change: a new run is <c>run.started</c>; a run whose status changed to <c>completed</c> is
    /// <c>run.completed</c>, or <c>run.vetoed</c> when its outcome is <c>vetoed</c>; to <c>failed</c> or
    /// <c>cancelled</c>, <c>run.failed</c> or <c>run.cancelled</c>; to <c>waiting_on_input</c>, <c>input.required</c>.
    /// Anything else (no status change, back to <c>active</c>) is no event.
    /// </summary>
    public static string? ForRun(bool added, GenericRunStatus? before, GenericRunStatus after, string? outcome)
    {
        if (added)
        {
            return RunStarted;
        }

        if (before == after)
        {
            return null;
        }

        return after switch
        {
            GenericRunStatus.Completed => string.Equals(outcome, RunDriverRules.VetoedOutcome, StringComparison.Ordinal) ? RunVetoed : RunCompleted,
            GenericRunStatus.Failed => RunFailed,
            GenericRunStatus.Cancelled => RunCancelled,
            GenericRunStatus.WaitingOnInput => InputRequired,
            _ => null,
        };
    }

    /// <summary>The event of a gate change: a new pending gate is <c>gate.pending</c>; a pending gate approved or
    /// rejected is <c>gate.decided</c>. A cancelled gate (its run moved on or ended) is no event.</summary>
    public static string? ForGate(bool added, GateStatus? before, GateStatus after)
    {
        if (added)
        {
            return after == GateStatus.Pending ? GatePending : null;
        }

        return before == GateStatus.Pending && after is GateStatus.Approved or GateStatus.Rejected ? GateDecided : null;
    }

    /// <summary>Whether a webhook subscribed to <paramref name="subscribed"/> receives <paramref name="eventType"/>.</summary>
    public static bool Receives(IReadOnlyCollection<string> subscribed, string eventType)
    {
        ArgumentNullException.ThrowIfNull(subscribed);
        return subscribed.Contains(eventType, StringComparer.Ordinal);
    }
}

/// <summary>The checked fields of a webhook: its URL (trimmed), host, and events in §4.114's order without repeats.</summary>
public sealed record AppWebhookFields(string Url, string Host, IReadOnlyList<string> Events);

/// <summary>Where a delivery stands after an attempt (the stored status is the entity's enum of the same names).</summary>
public enum AppWebhookAttemptState
{
    Pending = 0,
    Delivered = 1,
    Failed = 2,
}

/// <summary>A delivery's state after an attempt and when the next one is due (<c>null</c> when none is).</summary>
public sealed record AppWebhookAttemptResult(AppWebhookAttemptState State, DateTimeOffset? NextAttemptAt);

/// <summary>
/// FR-498, §4.114 (1.0.0, M104): the pure rules of app webhooks: the URL and events, the limit of 5 per app, the retry
/// schedule, pausing, the body and the signature (the 0.8.0 scheme, <see cref="PipelineWebhookSignature"/>).
/// </summary>
public static class AppWebhookRules
{
    /// <summary>FR-498: an app has at most 5 webhooks.</summary>
    public const int MaxPerApp = 5;

    /// <summary>The limit <c>LIMIT_EXCEEDED</c> names in <c>reason</c>.</summary>
    public const string WebhooksLimit = "webhooks";

    public const string EventHeader = "X-Tevrin-Event";

    /// <summary>§4.114: a webhook with this many failed deliveries in a row is paused and its owner told.</summary>
    public const int PauseAfterFailures = 20;

    /// <summary>The response body is never used; at most this much is read.</summary>
    public const int MaxResponseBytes = 4 * 1024;

    /// <summary>§4.114: a 2xx within 10 s is success.</summary>
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);

    /// <summary>§4.114: after a failed attempt the next is due after 1 min, 5 min, 30 min, 2 h, then 12 h; a sixth failure
    /// is final.</summary>
    public static IReadOnlyList<TimeSpan> RetryDelays { get; } =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(12)];

    /// <summary>The first attempt and the 5 retries.</summary>
    public static int MaxAttempts => RetryDelays.Count + 1;

    /// <summary>A claimed attempt is due again after this if its sender died (longer than any attempt can take).</summary>
    public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(2);

    /// <summary>D-1.0.0-64: an attempt handed to the job queue isn't queued again for this long (a lost job is re-queued
    /// after it; a duplicate job finds the attempt already made and does nothing).</summary>
    public static readonly TimeSpan QueueLease = TimeSpan.FromMinutes(10);

    /// <summary>D-1.0.0-64: a test ping newer than this refuses another (429); an older pending one (waiting to retry) is
    /// superseded by the new one.</summary>
    public static readonly TimeSpan PingInterval = TimeSpan.FromMinutes(1);

    /// <summary>D-1.0.0-64: one attempt in flight per webhook; a job that finds another one sending retries after this.</summary>
    public static readonly TimeSpan BusyRetry = TimeSpan.FromSeconds(15);

    /// <summary>§4.114: deliveries are kept 30 days.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    /// <summary>
    /// FR-498, §4.107: an <c>https://</c> URL on port 443 (at most 2,000 characters) with a public host name or literal
    /// address, no user name, fragment or placeholder, and not a denied host; and one or more §4.114 events. Every problem
    /// is reported at once as <c>VALIDATION</c>, each detail <c>"field: message"</c>.
    /// </summary>
    public static Result<AppWebhookFields> Validate(string? url, IReadOnlyList<string>? events, IEnumerable<string> deniedHosts)
    {
        var problems = new List<string>();
        var (trimmed, host, urlProblem) = CheckUrl(url, deniedHosts);
        if (urlProblem is not null)
        {
            problems.Add($"url: {urlProblem}");
        }

        var (ordered, eventsProblem) = CheckEvents(events);
        if (eventsProblem is not null)
        {
            problems.Add($"events: {eventsProblem}");
        }

        return problems.Count == 0
            ? Result.Success(new AppWebhookFields(trimmed!, host!, ordered!))
            : Result.Failure<AppWebhookFields>(new DomainError(EngineErrorCodes.Validation, "The webhook is invalid.") { Details = problems });
    }

    /// <summary>The URL trimmed and its host, or why it can't be a webhook URL (§4.107's static rules).</summary>
    public static (string? Url, string? Host, string? Problem) CheckUrl(string? url, IEnumerable<string> deniedHosts)
    {
        ArgumentNullException.ThrowIfNull(deniedHosts);
        var trimmed = url?.Trim();
        if (trimmed is not null && (trimmed.Contains('{', StringComparison.Ordinal) || trimmed.Contains('}', StringComparison.Ordinal)))
        {
            return (null, null, "A webhook URL can't contain placeholders.");
        }

        var (parsed, problem) = HttpToolRules.ParseUrl(trimmed);
        if (parsed is null)
        {
            return (null, null, problem!.Replace("a tool may call", "a webhook may use", StringComparison.Ordinal));
        }

        return HttpToolAddresses.IsDenied(parsed.Host, deniedHosts)
            ? (null, null, $"The host '{parsed.Host}' is denied on this instance.")
            : (trimmed, parsed.Host, null);
    }

    /// <summary>The events in §4.114's order without repeats, or why they aren't valid (none, or an unknown one).</summary>
    public static (IReadOnlyList<string>? Events, string? Problem) CheckEvents(IReadOnlyList<string>? events)
    {
        if (events is null || events.Count == 0)
        {
            return (null, "Choose at least one event.");
        }

        var unknown = events.Where(e => !AppWebhookEvents.All.Contains(e, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        return unknown.Count > 0
            ? (null, $"Unknown event(s): {string.Join(", ", unknown)}. Use {string.Join(", ", AppWebhookEvents.All)}.")
            : ([.. AppWebhookEvents.All.Where(e => events.Contains(e, StringComparer.Ordinal))], null);
    }

    /// <summary>FR-498: <c>null</c> when an app holding <paramref name="currentCount"/> webhooks may add one, else 409
    /// <c>LIMIT_EXCEEDED</c> naming <see cref="WebhooksLimit"/>.</summary>
    public static DomainError? CheckAdd(int currentCount) =>
        currentCount < MaxPerApp
            ? null
            : new DomainError(EngineErrorCodes.LimitExceeded, $"An app can have at most {MaxPerApp} webhooks.") { Reason = WebhooksLimit };

    /// <summary>§4.114: a status in 200–299 is delivered.</summary>
    public static bool IsSuccess(int? status) => status is >= 200 and <= 299;

    /// <summary>
    /// §4.114: the state after attempt number <paramref name="attempts"/> (1-based) ended at <paramref name="now"/>:
    /// delivered on success; otherwise pending with the next attempt after <see cref="RetryDelays"/>[attempts − 1], or
    /// failed after the sixth attempt.
    /// </summary>
    public static AppWebhookAttemptResult After(bool delivered, int attempts, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);
        if (delivered)
        {
            return new AppWebhookAttemptResult(AppWebhookAttemptState.Delivered, null);
        }

        return attempts < MaxAttempts
            ? new AppWebhookAttemptResult(AppWebhookAttemptState.Pending, now + RetryDelays[attempts - 1])
            : new AppWebhookAttemptResult(AppWebhookAttemptState.Failed, null);
    }

    /// <summary>§4.114: whether a webhook whose failed-delivery streak reached <paramref name="failureStreak"/> pauses.</summary>
    public static bool ShouldPause(int failureStreak) => failureStreak >= PauseAfterFailures;

    /// <summary>
    /// §4.114, §4.72: the <c>X-Tevrin-Signature</c> value for <paramref name="body"/> at <paramref name="timestamp"/>: one
    /// <c>v1</c> per secret, current first. During a rotation's 24-hour overlap both secrets sign, so a receiver still on the
    /// previous one verifies (<see cref="PipelineWebhookSignature.Verify"/> accepts any <c>v1</c> that matches).
    /// </summary>
    public static string Signature(IReadOnlyList<string> secrets, long timestamp, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        if (secrets.Count == 0)
        {
            throw new ArgumentException("A webhook is signed with at least one secret.", nameof(secrets));
        }

        var header = new StringBuilder("t=").Append(timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var secret in secrets)
        {
            header.Append(",v1=").Append(PipelineWebhookSignature.Compute(secret, timestamp, body));
        }

        return header.ToString();
    }

    /// <summary>
    /// §4.114: the body, <c>{ id, type, createdAt, app: { id, clientId }, workflow: { slug, version }, run: { id, pipeline,
    /// status, subject }, gate?: { id, type, stage } }</c>, as UTF-8 JSON in that order. It carries ids and states only,
    /// never artefact content. A test delivery (<c>ping</c>) has no workflow or run.
    /// </summary>
    public static byte[] Body(AppWebhookMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("id", message.Id);
            json.WriteString("type", message.Type);
            json.WriteString("createdAt", message.CreatedAt.UtcDateTime);
            json.WriteStartObject("app");
            json.WriteString("id", message.AppId);
            json.WriteString("clientId", message.ClientId);
            json.WriteEndObject();
            if (message.Run is { } run)
            {
                json.WriteStartObject("workflow");
                json.WriteString("slug", run.Workflow);
                json.WriteString("version", run.Version);
                json.WriteEndObject();
                json.WriteStartObject("run");
                json.WriteString("id", run.Id);
                json.WriteString("pipeline", run.Pipeline);
                json.WriteString("status", run.Status);
                json.WriteString("subject", run.Subject);
                json.WriteEndObject();
            }

            if (message.Gate is { } gate)
            {
                json.WriteStartObject("gate");
                json.WriteString("id", gate.Id);
                json.WriteString("type", gate.Type);
                json.WriteString("stage", gate.Stage);
                json.WriteEndObject();
            }

            json.WriteEndObject();
        }

        return buffer.ToArray();
    }
}

/// <summary>§4.114: what a delivery's body says (<see cref="AppWebhookRules.Body"/>).</summary>
public sealed record AppWebhookMessage(Guid Id, string Type, DateTimeOffset CreatedAt, Guid AppId, string ClientId, AppWebhookRunRef? Run, AppWebhookGateRef? Gate);

/// <summary>The run of an event: its workflow (slug and pinned version), public pipeline id, generic status and subject.</summary>
public sealed record AppWebhookRunRef(Guid Id, string Workflow, string? Version, string Pipeline, string Status, string Subject);

/// <summary>The gate of a <c>gate.*</c> event.</summary>
public sealed record AppWebhookGateRef(Guid Id, string Type, string? Stage);
