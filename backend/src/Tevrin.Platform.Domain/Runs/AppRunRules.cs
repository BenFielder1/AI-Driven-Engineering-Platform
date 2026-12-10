using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Platform.Domain.Runs;

/// <summary>Which §4.113 quota a start would exceed (wire names <c>activeRuns</c>, <c>dailyRuns</c>, <c>workspaces</c>).</summary>
public enum AppRunQuota
{
    ActiveRuns = 0,
    DailyRuns = 1,
    Workspaces = 2,
}

/// <summary>§4.113: the app's counts a start is decided on, and the limits (options <c>Consumer:Limits:*</c>).</summary>
public sealed record AppRunCounts(int ActiveRuns, int StartsToday, int WorkspacesOfPack, bool NewWorkspace);

/// <summary>§4.113, D-1.0.0-28: the quota limits (10 active runs per app, 1,000 starts per app per UTC day, 10,000
/// workspaces per app and pack).</summary>
public sealed record AppRunLimits(int ActiveRuns, int DailyRuns, int WorkspacesPerPack);

/// <summary>
/// FR-492, FR-494, §4.112, §4.113 (1.0.0, M103): the pure rules of an app's run starts and decisions. Subjects, the public
/// pipeline id, idempotency keys and the request hash, the quotas with their <c>Retry-After</c>, the workspace's name, the
/// actor of an app's decision and its <c>decidedBy</c> label.
/// </summary>
public static partial class AppRunRules
{
    /// <summary>§4.112: the subject of a start that gives none.</summary>
    public const string DefaultSubject = "default";

    public const int SubjectMaxLength = 128;

    public const int IdempotencyKeyMaxLength = 128;

    /// <summary>FR-494: the longest <c>decidedBy</c> label.</summary>
    public const int DecidedByMaxLength = 200;

    /// <summary>§4.113: how long a key replays its run.</summary>
    public static readonly TimeSpan IdempotencyWindow = TimeSpan.FromHours(24);

    /// <summary>§4.113: the <c>Retry-After</c> of the active-runs quota (a run must end first; no fixed time).</summary>
    public static readonly TimeSpan ActiveRunsRetryAfter = TimeSpan.FromSeconds(60);

    /// <summary>FR-494: the audit actor of an app's decision or start: <c>app:&lt;clientId&gt;</c>.</summary>
    public static string Actor(string clientId)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientId);
        return "app:" + clientId;
    }

    /// <summary>§4.112: the subject a start uses: the given one when it matches <c>^[A-Za-z0-9._:@-]{1,128}$</c>,
    /// <see cref="DefaultSubject"/> when omitted; else 400 <c>VALIDATION</c> on <c>subject</c>.</summary>
    public static Result<string> Subject(string? subject)
    {
        if (subject is null)
        {
            return Result.Success(DefaultSubject);
        }

        return SubjectPattern().IsMatch(subject)
            ? Result.Success(subject)
            : Invalid<string>("subject", "subject must be 1–128 characters of letters, digits and . _ : @ -");
    }

    /// <summary>A subject filter (<c>?subject=</c>): <c>null</c> when absent, else it must be a valid subject.</summary>
    public static bool IsValidSubject(string subject) => subject is not null && SubjectPattern().IsMatch(subject);

    /// <summary>§4.113: an <c>Idempotency-Key</c> is 1–128 visible ASCII characters (<c>!</c> to <c>~</c>).</summary>
    public static DomainError? CheckIdempotencyKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Length is >= 1 and <= IdempotencyKeyMaxLength && key.All(c => c is >= '!' and <= '~')
            ? null
            : new DomainError(EngineErrorCodes.Validation, "Idempotency-Key must be 1–128 visible ASCII characters.") { Field = "Idempotency-Key" };
    }

    /// <summary>§4.113: requests are compared by the lowercase hex SHA-256 of their raw body bytes.</summary>
    public static string RequestHash(ReadOnlySpan<byte> body) => Convert.ToHexStringLower(SHA256.HashData(body));

    /// <summary>§4.113 for a key the app has used: <c>null</c> when it has expired (a new run starts and replaces it),
    /// <c>true</c> to replay its run (same body), <c>false</c> for 409 <c>IDEMPOTENCY_CONFLICT</c>.</summary>
    public static bool? Replay(string storedHash, DateTimeOffset storedAt, string requestHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(storedHash);
        ArgumentNullException.ThrowIfNull(requestHash);
        if (now - storedAt >= IdempotencyWindow)
        {
            return null;
        }

        return string.Equals(storedHash, requestHash, StringComparison.Ordinal);
    }

    /// <summary>409 <c>IDEMPOTENCY_CONFLICT</c>.</summary>
    public static DomainError IdempotencyConflict() =>
        new(EngineErrorCodes.IdempotencyConflict, "This idempotency key was used for a different request.");

    /// <summary>
    /// D-1.0.0-60: a pipeline as an app names it: an official pack's pipelines by their registered id, a user pack's as
    /// <c>&lt;slug&gt;.&lt;key&gt;</c>. Returns the key the snapshot (or the registry) uses, or <c>null</c> when the
    /// name doesn't belong to the pack.
    /// </summary>
    public static string? PipelineKey(string slug, bool official, string pipeline)
    {
        ArgumentException.ThrowIfNullOrEmpty(slug);
        if (string.IsNullOrWhiteSpace(pipeline))
        {
            return null;
        }

        if (official)
        {
            return pipeline;
        }

        var prefix = slug + ".";
        return pipeline.Length > prefix.Length && pipeline.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? pipeline[prefix.Length..] : null;
    }

    /// <summary>D-1.0.0-60: the public id of a run's pipeline (<see cref="PipelineKey"/>'s inverse).</summary>
    public static string PublicPipelineId(string slug, bool official, string key) => official ? key : PackKeys.PipelineId(slug, key);

    /// <summary>§4.112: the workspace project's name, <c>"&lt;app name&gt; / &lt;slug&gt; / &lt;subject&gt;"</c>, cut to the
    /// project name limit.</summary>
    public static string WorkspaceName(string appName, string slug, string subject, int maxLength = 200)
    {
        var name = $"{appName} / {slug} / {subject}";
        return name.Length <= maxLength ? name : name[..maxLength];
    }

    /// <summary>
    /// §4.112, §4.113: the first quota a start would exceed, with its <c>Retry-After</c>, or <c>null</c>. Active runs: the
    /// app already has <see cref="AppRunLimits.ActiveRuns"/> (a fixed minute); daily starts: as many starts since UTC
    /// midnight (until the next one); workspaces: a new subject when the app already has that many for the pack.
    /// </summary>
    public static DomainError? CheckQuota(AppRunCounts counts, AppRunLimits limits, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentNullException.ThrowIfNull(limits);
        if (counts.NewWorkspace && counts.WorkspacesOfPack >= limits.WorkspacesPerPack)
        {
            return Quota(AppRunQuota.Workspaces, limits.WorkspacesPerPack, TimeSpan.FromHours(1));
        }

        if (counts.ActiveRuns >= limits.ActiveRuns)
        {
            return Quota(AppRunQuota.ActiveRuns, limits.ActiveRuns, ActiveRunsRetryAfter);
        }

        if (counts.StartsToday >= limits.DailyRuns)
        {
            return Quota(AppRunQuota.DailyRuns, limits.DailyRuns, StartOfNextUtcDay(now) - now.ToUniversalTime());
        }

        return null;
    }

    /// <summary>The UTC midnight that starts the day of <paramref name="now"/>.</summary>
    public static DateTimeOffset StartOfUtcDay(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero);
    }

    /// <summary>The quota's wire name (the problem's <c>reason</c>).</summary>
    public static string WireName(AppRunQuota quota) => quota switch
    {
        AppRunQuota.ActiveRuns => "activeRuns",
        AppRunQuota.DailyRuns => "dailyRuns",
        _ => "workspaces",
    };

    /// <summary>FR-494: an optional <c>decidedBy</c> label: trimmed, at most 200 characters, no control characters.</summary>
    public static Result<string?> DecidedBy(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return Result.Success<string?>(null);
        }

        var trimmed = label.Trim();
        return trimmed.Length > DecidedByMaxLength || trimmed.Any(char.IsControl)
            ? Invalid<string?>("decidedBy", $"decidedBy must be at most {DecidedByMaxLength} characters, with no control characters.")
            : Result.Success<string?>(trimmed);
    }

    private static DateTimeOffset StartOfNextUtcDay(DateTimeOffset now) => StartOfUtcDay(now).AddDays(1);

    private static DomainError Quota(AppRunQuota quota, int limit, TimeSpan retryAfter) =>
        new(EngineErrorCodes.QuotaExceeded, string.Create(CultureInfo.InvariantCulture, $"The app has reached its {WireName(quota)} limit of {limit}. Try again later."))
        {
            Reason = WireName(quota),
            RetryAfter = retryAfter < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : retryAfter,
        };

    private static Result<T> Invalid<T>(string field, string message) =>
        Result.Failure<T>(new DomainError(EngineErrorCodes.Validation, message) { Field = field });

    // \z, not $: $ also matches before a trailing newline.
    [GeneratedRegex(@"^[A-Za-z0-9._:@-]{1,128}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SubjectPattern();
}
