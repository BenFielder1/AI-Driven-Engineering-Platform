using Tevrin.Domain.Execution;

namespace Tevrin.Domain.Entities;

/// <summary>One step of an approved plan version (FR-30–FR-34).</summary>
public sealed class ExecutionStep
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ProjectId { get; set; }

    /// <summary>The release version the step belongs to (§4.10); that of its plan.</summary>
    public Guid ReleaseVersionId { get; set; }

    public Guid PlanArtifactId { get; set; }

    public int StepNumber { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Task { get; set; } = string.Empty;

    public IReadOnlyList<DeclaredFile> DeclaredFiles { get; set; } = [];

    /// <summary>Earlier step numbers this step depends on.</summary>
    public IReadOnlyList<int> Dependencies { get; set; } = [];

    public string? UserInstructions { get; set; }

    /// <summary>The specialist assigned to the step (FR-121; <c>generalist</c> without a stack); null for 0.1.0 plans.</summary>
    public string? AgentKey { get; set; }

    /// <summary>The 0.2.0 preset key the step was planned with, kept for history display when <see cref="AgentKey"/> was mapped to a 0.4.0 specialist (§4.23); null otherwise.</summary>
    public string? LegacyAgentKey { get; set; }

    /// <summary>Requirement IDs the step covers (FR-76).</summary>
    public IReadOnlyList<string> Covers { get; set; } = [];

    /// <summary>FR-635, §4.135 (M133): specification headings whose full text the step needs. Null: the plan didn't declare them (an older
    /// plan); empty: it declared none (<see cref="PlanStepFields.AreDeclared"/>).</summary>
    public IReadOnlyList<string>? Sections { get; set; }

    /// <summary>FR-635, §4.135 (M133): files the step reads but doesn't change; null when not declared.</summary>
    public IReadOnlyList<string>? Reads { get; set; }

    /// <summary>FR-635, §4.137 (M133): shared resources the step changes (e.g. a lockfile or the migrations); null when not declared.</summary>
    public IReadOnlyList<string>? Shared { get; set; }

    public StepStatus Status { get; set; } = StepStatus.Pending;

    public int Attempt { get; set; }

    public IReadOnlyList<GuardianViolation>? Violations { get; set; }

    public IReadOnlyList<FileManifestEntry>? FileManifest { get; set; }

    /// <summary>The branch the step was committed on (FR-34).</summary>
    public string? BranchName { get; set; }

    public string? CommitSha { get; set; }

    /// <summary>FR-256: <c>plan</c> for the approved plan's steps, <c>build_fix</c> for steps planned after a failed build check.</summary>
    public StepOrigin Origin { get; set; } = StepOrigin.Plan;

    /// <summary>The build check a <c>build_fix</c> step fixes; null for plan steps.</summary>
    public Guid? BuildCheckId { get; set; }

    /// <summary>FR-632, FR-633 (M132): the commit the step's worktree started from; null before its first attempt.</summary>
    public string? BaseCommit { get; set; }

    /// <summary>FR-632 (M132): the private ref in the working copy that holds the step's edits; null when there are none.</summary>
    public string? CheckpointRef { get; set; }

    /// <summary>FR-632, §4.136 (M132): the newest hand-off note of the current attempt (at most 4,000 characters).</summary>
    public string? HandOff { get; set; }

    /// <summary>FR-632, §4.136 (M132): continuations started in the current attempt.</summary>
    public int Continuations { get; set; }

    /// <summary>FR-637, §4.137 (M133): how often the step's change didn't fit the branch's newest commit (<see cref="StepJoinRules"/>).</summary>
    public int JoinFailures { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public uint RowVersion { get; set; }
}
