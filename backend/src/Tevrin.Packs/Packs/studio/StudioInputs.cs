using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-398: what the studio's compiled guards and handler read besides what the engine hands
/// them: a <c>veto:</c> guard and a handler get no artifacts at all. So the host (<c>StudioPipelineRegistration</c>)
/// supplies the run's artifacts from its artifact store, as the careers inputs source does. FR-518 (1.0.0): the converted
/// checks are rules, which read the inputs they declare through the engine instead.
/// </summary>
public interface IStudioInputsSource
{
    /// <summary>
    /// The content run <paramref name="runId"/> reads for <paramref name="artifactKey"/>: the version it pinned at start
    /// for a project-scope artifact (FR-352), else the run's newest current plain version (not a variant; not superseded,
    /// invalidated, rejected or corrupted). For <c>package</c> that is the promoted, chosen variant (FR-349). <c>null</c>
    /// when the run has none.
    /// </summary>
    Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken);

    /// <summary>
    /// FR-405: the <c>warning</c> findings the fact-checker returned (FR-350, stored on the attempt's agent run) for the
    /// attempt that produced the run's current <c>script</c>, in the order the fact-checker gave them. Rejected attempts'
    /// findings aren't included.
    /// </summary>
    Task<IReadOnlyList<ScriptWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken);
}

/// <summary>FR-402, FR-405: one fact-checker <c>warning</c> finding on the script.</summary>
public sealed record ScriptWarning(string? Path, string? Claim, string Reason);

/// <summary>
/// FR-401, §4.89 V1: the earlier runs the repeat veto compares with. A veto guard gets no stage facts (FR-398), so the host
/// reads them from its run and artifact stores.
/// </summary>
public interface ITopicHistorySource
{
    /// <summary>The run's own start time and the other <c>content-studio</c> runs of the run's project (any status), each
    /// with its current <c>topic</c>; <c>null</c> when the run isn't found.</summary>
    Task<TopicHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken);
}

/// <summary>§4.89: this run's start (<paramref name="StartedAt"/>) and the project's other runs.</summary>
public sealed record TopicHistory(DateTimeOffset StartedAt, IReadOnlyList<PriorTopic> Others);

/// <summary>
/// §4.89: another run: its id, start, generic status, completion time, outcome (<c>vetoed</c>, or <c>null</c>) and its
/// current <c>topic</c> JSON (<c>null</c> when it has none).
/// </summary>
public sealed record PriorTopic(
    Guid RunId, DateTimeOffset StartedAt, GenericRunStatus Status, DateTimeOffset? CompletedAt, string? Outcome, string? Topic);
