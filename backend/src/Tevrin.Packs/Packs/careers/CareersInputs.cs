using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>
/// FR-378: what the careers guards and handlers read besides what the engine hands them. A <c>validate:</c> guard gets
/// only the output being checked (<see cref="StageOutputFact"/>); a <c>requires:</c> or <c>veto:</c> guard and a handler
/// get no artifacts at all. So the host (M76b, <c>CareersPipelineRegistration</c>) supplies the run's artifacts from its
/// artifact store, as the coach's <c>IVelocityInputsSource</c> does.
/// </summary>
public interface ICareersInputsSource
{
    /// <summary>
    /// The content run <paramref name="runId"/> reads for <paramref name="artifactKey"/>: the version it pinned at start
    /// for a project-scope artifact (FR-352, §4.76), else the run's newest current version (not superseded, invalidated,
    /// rejected or corrupted). <c>null</c> when the run has none.
    /// </summary>
    Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken);

    /// <summary>
    /// FR-387: the <c>warning</c> findings the fact-checker returned (FR-350, stored on the attempt's agent run) for the
    /// attempts that produced the run's current <c>tailored_cv</c> and <c>cover_letter</c>, in stage order (<c>tailor</c>
    /// then <c>letter</c>) and then the order the fact-checker gave them. Rejected attempts' findings aren't included.
    /// </summary>
    Task<IReadOnlyList<FactCheckWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken);
}

/// <summary>FR-385, FR-387: one fact-checker <c>warning</c> finding on stage <paramref name="StageId"/>'s output.</summary>
public sealed record FactCheckWarning(string StageId, string? Path, string? Claim, string Reason);

/// <summary>
/// FR-382, §4.78: the other runs the duplicate veto compares with. The host reads them from its run and artifact stores.
/// </summary>
public interface IPostingHistorySource
{
    /// <summary>The run's own start time and every other <c>job-application</c> run in the run's project (any status),
    /// or <c>null</c> when the run isn't found.</summary>
    Task<PostingHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken);
}

/// <summary>§4.78: this run's start (<paramref name="StartedAt"/>) and the project's other runs.</summary>
public sealed record PostingHistory(DateTimeOffset StartedAt, IReadOnlyList<PriorPosting> Others);

/// <summary>
/// §4.78: another run: its id, start, generic status, and its current <c>job_posting</c> and <c>job</c> JSON (either
/// <c>null</c> when it has none). The veto computes its identity from them.
/// </summary>
public sealed record PriorPosting(Guid RunId, DateTimeOffset StartedAt, GenericRunStatus Status, string? JobPosting, string? Job);
