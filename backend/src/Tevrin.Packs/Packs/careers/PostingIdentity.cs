using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>
/// §4.78: a posting's identity: its normalised <c>url</c> when present, else
/// <c>lower(trim(company)) + "|" + lower(trim(title))</c> from the scout's <c>job</c>. To normalise a URL: lower-case the
/// scheme and host and drop a leading <c>www.</c>; drop the fragment, the query parameters <c>utm_*</c>, <c>ref</c>,
/// <c>source</c> and <c>trk</c>, and a trailing <c>/</c>; sort the remaining query parameters. A URL that isn't absolute
/// is its trimmed text.
/// </summary>
public static class PostingIdentity
{
    private static readonly string[] DroppedParameters = ["ref", "source", "trk"];

    /// <summary>The identity, or <c>null</c> when there's no URL and no company or title to fall back on.</summary>
    public static string? Of(string? url, string? company, string? title)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            return NormaliseUrl(url);
        }

        var c = (company ?? string.Empty).Trim().ToLowerInvariant();
        var t = (title ?? string.Empty).Trim().ToLowerInvariant();
        return c.Length == 0 && t.Length == 0 ? null : c + "|" + t;
    }

    /// <summary>The identity of a run's <c>job_posting</c> (its <c>url</c>) and <c>job</c> (company and title) JSON, either
    /// <c>null</c>. Malformed JSON throws <see cref="FormatException"/>.</summary>
    public static string? Of(string? jobPostingJson, string? jobJson)
    {
        var posting = jobPostingJson is null ? null : JobPosting.Read(jobPostingJson);
        if (!string.IsNullOrWhiteSpace(posting?.Url))
        {
            return NormaliseUrl(posting.Url);
        }

        var job = jobJson is null ? null : Job.Read(jobJson);
        return Of(null, job?.Company, job?.Title);
    }

    public static string NormaliseUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var text = url.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return text;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        var port = uri.IsDefaultPort ? string.Empty : ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
        var path = uri.AbsolutePath.TrimEnd('/');
        var parameters = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Dropped(p.Split('=', 2)[0]))
            .Order(StringComparer.Ordinal)
            .ToList();
        var query = parameters.Count == 0 ? string.Empty : "?" + string.Join('&', parameters);
        return $"{uri.Scheme.ToLowerInvariant()}://{host}{port}{path}{query}";
    }

    private static bool Dropped(string name) =>
        name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
        || DroppedParameters.Contains(name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>§4.78: another run's identity, start and generic status.</summary>
public sealed record PriorIdentity(Guid RunId, DateTimeOffset StartedAt, GenericRunStatus Status, string? Identity);

/// <summary>
/// FR-382, §4.78: the duplicate-posting veto, pure. It finds every other run in the project that isn't cancelled, started
/// within <see cref="WindowDays"/> days before this run's start, and has the same identity. Runs that were vetoed count
/// (they end <c>completed</c>), so a repeat of a poor fit is caught too. Runs started after this one don't count (when two
/// start together, the later is the duplicate; an equal start time is broken by run id, which is time-ordered), so the
/// first of two concurrent runs isn't vetoed by the second. <c>allowDuplicate</c> skips the check.
/// One finding per matching run, oldest first: <c>D1: same posting as run &lt;id&gt; started &lt;yyyy-MM-dd&gt;</c> (UTC).
/// </summary>
public static class DuplicatePostingRules
{
    /// <summary>D-0.9.0-11: the duplicate window.</summary>
    public const int WindowDays = 180;

    public static IReadOnlyList<string> Check(
        Guid runId, DateTimeOffset startedAt, string? identity, bool allowDuplicate, IEnumerable<PriorIdentity> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        if (allowDuplicate || identity is null)
        {
            return [];
        }

        var since = startedAt.AddDays(-WindowDays);
        return [.. others
            .Where(o => o.RunId != runId
                && o.Status != GenericRunStatus.Cancelled
                && string.Equals(o.Identity, identity, StringComparison.Ordinal)
                && o.StartedAt >= since
                && (o.StartedAt < startedAt || (o.StartedAt == startedAt && o.RunId.CompareTo(runId) < 0)))
            .OrderBy(o => o.StartedAt)
            .ThenBy(o => o.RunId)
            .Select(o => $"D1: same posting as run {o.RunId} started {o.StartedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}")];
    }
}

/// <summary>FR-382: <c>careers.duplicate-posting</c>, the engine adapter of <see cref="DuplicatePostingRules"/> (a veto on
/// <c>scout</c>, after the scout wrote <c>job</c>). It fails with one reason per duplicate; the engine stores them as the
/// veto's findings and ends the run <c>vetoed</c>.</summary>
public sealed class DuplicatePostingGuard(ICareersInputsSource inputs, IPostingHistorySource history) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var postingJson = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.JobPosting, cancellationToken).ConfigureAwait(false);
        if (postingJson is null)
        {
            return GuardResult.Fail("careers.duplicate-posting: the run has no job_posting.");
        }

        var read = await history.ReadAsync(context, cancellationToken).ConfigureAwait(false);
        if (read is null)
        {
            return GuardResult.Fail("careers.duplicate-posting: the run's history couldn't be read.");
        }

        try
        {
            var posting = JobPosting.Read(postingJson);
            if (posting.AllowDuplicate)
            {
                return GuardResult.Pass;
            }

            var jobJson = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Job, cancellationToken).ConfigureAwait(false);
            var identity = PostingIdentity.Of(postingJson, jobJson);
            var others = read.Others.Select(o => new PriorIdentity(o.RunId, o.StartedAt, o.Status, OtherIdentity(o)));
            var findings = DuplicatePostingRules.Check(context.RunId, read.StartedAt, identity, posting.AllowDuplicate, others);
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("careers.duplicate-posting: " + e.Message);
        }
    }

    /// <summary>Another run's identity; one whose artifacts don't parse has none (it can't make this run a duplicate).</summary>
    private static string? OtherIdentity(PriorPosting other)
    {
        try
        {
            return PostingIdentity.Of(other.JobPosting, other.Job);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
