using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>
/// FR-378 (moved to the tests in 1.1.0, FR-621): what the careers rules read besides the engine's facts, as the tests fake
/// it. The pack itself has no inputs source any more: every careers check, computation and template declares its inputs
/// and the engine resolves them; <c>CareersRuleHarness</c> builds those inputs from these fakes as the engine would.
/// </summary>
public interface ICareersInputsSource
{
    /// <summary>The content run <paramref name="runId"/> reads for <paramref name="artifactKey"/>, or <c>null</c>.</summary>
    Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken);

    /// <summary>FR-387: the fact-checker's <c>warning</c> findings on the run's current <c>tailored_cv</c> and
    /// <c>cover_letter</c>, in stage order (<c>tailor</c> then <c>letter</c>).</summary>
    Task<IReadOnlyList<FactCheckWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken);
}

/// <summary>FR-385, FR-387: one fact-checker <c>warning</c> finding on stage <paramref name="StageId"/>'s output.</summary>
public sealed record FactCheckWarning(string StageId, string? Path, string? Claim, string Reason);

/// <summary>FR-382, §4.78: the other runs the duplicate veto compares with (the engine's <c>from_runs</c> candidates).</summary>
public interface IPostingHistorySource
{
    /// <summary>The run's own start time and every other <c>job-application</c> run in the run's project (any status), or
    /// <c>null</c> when the run isn't found.</summary>
    Task<PostingHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken);
}

/// <summary>§4.78: this run's start (<paramref name="StartedAt"/>) and the project's other runs.</summary>
public sealed record PostingHistory(DateTimeOffset StartedAt, IReadOnlyList<PriorPosting> Others);

/// <summary>§4.78: another run: its id, start, generic status, and its current <c>job_posting</c> and <c>job</c> JSON
/// (either <c>null</c> when it has none). <see cref="Vetoed"/>: it completed after a veto.</summary>
public sealed record PriorPosting(Guid RunId, DateTimeOffset StartedAt, GenericRunStatus Status, string? JobPosting, string? Job)
{
    public bool Vetoed { get; init; }
}
