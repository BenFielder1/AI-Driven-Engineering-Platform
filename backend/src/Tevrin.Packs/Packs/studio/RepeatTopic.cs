using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Studio;

/// <summary>§4.89 V1: another run's identity for the repeat check: its id, start, status, completion, outcome and topic
/// slug (<c>null</c> when it has no readable topic).</summary>
public sealed record PriorSlug(
    Guid RunId, DateTimeOffset StartedAt, GenericRunStatus Status, DateTimeOffset? CompletedAt, string? Outcome, string? Slug);

/// <summary>
/// FR-401, §4.89 V1: the repeat-topic rule, pure. A run's topic repeats an earlier run's when their working titles share a
/// slug (<see cref="StudioText.Slug"/>). As the scout's <c>from_runs</c> input reads them (status <c>completed</c>, window
/// <c>365d</c>), only completed runs count, and only those that completed no more than <see cref="WindowDays"/> days
/// before this run started. A vetoed run made no video, so it doesn't count (otherwise each vetoed retry would restart
/// the window). <c>content_brief.allowRepeat</c> skips it.
/// </summary>
public static class RepeatTopicRules
{
    /// <summary>§4.89: the repeat window, as the scout's <c>from_runs</c> window (<c>365d</c>).</summary>
    public const int WindowDays = 365;

    /// <summary>One <c>V1: same topic as run &lt;id&gt; started &lt;yyyy-MM-dd&gt;</c> finding per earlier run with the same
    /// slug, oldest first; none when <paramref name="allowRepeat"/> or the slug is empty.</summary>
    public static IReadOnlyList<string> Check(
        Guid runId, DateTimeOffset startedAt, string? workingTitle, bool allowRepeat, IEnumerable<PriorSlug> others)
    {
        ArgumentNullException.ThrowIfNull(others);
        var slug = StudioText.Slug(workingTitle);
        if (allowRepeat || slug.Length == 0)
        {
            return [];
        }

        var since = startedAt.AddDays(-WindowDays);
        return [.. others
            .Where(o => o.RunId != runId
                && o.Status == GenericRunStatus.Completed
                && !string.Equals(o.Outcome, OnVetoDefinition.Vetoed, StringComparison.Ordinal)
                && string.Equals(o.Slug, slug, StringComparison.Ordinal)
                && (o.CompletedAt ?? o.StartedAt) >= since)
            .OrderBy(o => o.StartedAt)
            .ThenBy(o => o.RunId)
            .Select(o => $"V1: same topic as run {o.RunId} started {o.StartedAt.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}")];
    }
}

/// <summary>FR-401: <c>studio.repeat-topic</c>, the engine adapter of <see cref="RepeatTopicRules"/> (a veto on
/// <c>scout</c>, after the topic scout wrote <c>topic</c>). It fails with one reason per repeat; the engine stores them as
/// the veto's findings and ends the run <c>vetoed</c>.</summary>
public sealed class RepeatTopicGuard(IStudioInputsSource inputs, ITopicHistorySource history) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var topicJson = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.Topic, cancellationToken).ConfigureAwait(false);
        var briefJson = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ContentBrief, cancellationToken).ConfigureAwait(false);
        if (topicJson is null || briefJson is null)
        {
            return GuardResult.Fail($"studio.repeat-topic: the run has no {(topicJson is null ? StudioArtifacts.Topic : StudioArtifacts.ContentBrief)}.");
        }

        var read = await history.ReadAsync(context, cancellationToken).ConfigureAwait(false);
        if (read is null)
        {
            return GuardResult.Fail("studio.repeat-topic: the run's history couldn't be read.");
        }

        try
        {
            var brief = ContentBrief.Read(briefJson);
            var topic = Topic.Read(topicJson);
            var others = read.Others.Select(o => new PriorSlug(o.RunId, o.StartedAt, o.Status, o.CompletedAt, o.Outcome, SlugOf(o.Topic)));
            var findings = RepeatTopicRules.Check(context.RunId, read.StartedAt, topic.WorkingTitle, brief.AllowRepeat, others);
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("studio.repeat-topic: " + e.Message);
        }
    }

    /// <summary>Another run's slug; one whose topic doesn't parse has none (it can't make this run a repeat).</summary>
    private static string? SlugOf(string? topic)
    {
        if (topic is null)
        {
            return null;
        }

        try
        {
            return StudioText.Slug(Topic.Read(topic).WorkingTitle) is { Length: > 0 } slug ? slug : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
