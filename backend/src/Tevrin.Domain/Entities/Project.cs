using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Domain.Entities;

/// <summary>
/// The project aggregate (FR-5, §4.1). FR-614 (1.1.0): a Build project's phase, status, checkpoint, approval mode and review
/// counts live only on its pipeline run (<see cref="Lifecycle.BuildState"/>) and change only through the lifecycle state
/// machine; the old <c>projects</c> columns are unmapped from this type and kept, nullable, until PR 7 drops them (FR-615).
/// </summary>
public sealed class Project
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string Idea { get; set; } = string.Empty;

    /// <summary>FR-440, §4.101: what the project is for; never changes. Existing rows are <c>sdlc</c>.</summary>
    public ProjectKind Kind { get; init; } = ProjectKind.Sdlc;

    /// <summary>FR-441: an optional description (engine projects).</summary>
    public string? Description { get; set; }

    /// <summary>FR-440, FR-441: the pack an engine or app project runs (<see cref="PackRecord"/>); <c>null</c> for SDLC projects.</summary>
    public Guid? PackId { get; init; }

    /// <summary>The release version the lifecycle state belongs to (the one in development, or the latest released).</summary>
    public Guid? CurrentReleaseVersionId { get; set; }

    /// <summary>Denormalised: the highest <c>released</c> or <c>imported</c> version (§4.10); null when never released.</summary>
    public string? ReleasedVersion { get; set; }

    /// <summary>Denormalised: the version <c>in_development</c> or <c>awaiting_merge</c>; null when none.</summary>
    public string? DevelopmentVersion { get; set; }

    /// <summary>FR-65 release merge strategy.</summary>
    public MergeStrategy MergeStrategy { get; set; } = MergeStrategy.TevrinMerges;

    /// <summary>Tag prefix for release tags (§4.10, default <c>v</c>).</summary>
    public string TagPrefix { get; set; } = ReleaseVersion.DefaultTagPrefix;

    /// <summary>
    /// Denormalised (FR-117, §5 <c>project (changed)</c>): the pack ids of the current release version's stack composition,
    /// for the project list filter <c>?pack=</c> (GIN-indexed). Empty when the version has no composition.
    /// </summary>
    public IReadOnlyList<string> StackPacks { get; set; } = [];

    /// <summary>
    /// Engine and app projects (FR-440): the approval mode a new run starts with when its request names none (column
    /// <c>approval_mode</c>). <c>null</c> for Build projects, whose approval mode is on their run (FR-614). PR 7's pipeline
    /// defaults replace it (FR-652).
    /// </summary>
    public ApprovalMode? DefaultApprovalMode { get; set; }

    public decimal ComplianceThreshold { get; set; } = ProjectDefaults.ComplianceThreshold;

    public int MaxFilesPerStep { get; set; } = ProjectDefaults.MaxFilesPerStep;

    public int MaxReviewCycles { get; set; } = ProjectDefaults.MaxReviewCycles;

    /// <summary>FR-258: build-fix attempts per review cycle (0–10); 0 turns the build check off.</summary>
    public int MaxBuildFixAttempts { get; set; } = ProjectDefaults.MaxBuildFixAttempts;

    /// <summary>FR-631, §4.136 (M132): tool calls an execution agent may make in one conversation (40–200).</summary>
    public int MaxStepToolCalls { get; set; } = ProjectDefaults.MaxStepToolCalls;

    /// <summary>FR-636, §4.137 (M133): steps that may run at once (1–3).</summary>
    public int MaxParallelSteps { get; set; } = ProjectDefaults.MaxParallelSteps;

    public long? TokenBudget { get; set; }

    public long TokensUsed { get; set; }

    public bool ExecutionPaused { get; set; }

    /// <summary>FR-45: one rollback per project per minute.</summary>
    public DateTimeOffset? LastRollbackAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Optimistic concurrency token (PostgreSQL <c>xmin</c>); a stale update raises a conflict (409).</summary>
    public uint RowVersion { get; set; }
}
