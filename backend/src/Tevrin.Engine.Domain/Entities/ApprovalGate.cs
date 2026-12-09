using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Engine.Domain.Entities;

/// <summary>An approval gate (§4.2, FR-12–FR-15). At most one pending gate per (project, type).</summary>
public sealed class ApprovalGate
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ProjectId { get; set; }

    /// <summary>The release version the gate belongs to (§4.10); FR-334: <c>null</c> for a gate of a run without a subject,
    /// which belongs to the run alone (<see cref="PipelineRunId"/>).</summary>
    public Guid? ReleaseVersionId { get; set; }

    /// <summary>FR-294: the pipeline run the gate belongs to (nullable until the contract step, D-0.7.0-28).</summary>
    public Guid? PipelineRunId { get; set; }

    public string Type { get; set; } = string.Empty;

    public Guid? ArtifactId { get; set; }

    public GateStatus Status { get; set; } = GateStatus.Pending;

    /// <summary>Escalation gates only (FR-14, D3).</summary>
    public EscalationDecision? Decision { get; set; }

    /// <summary>Escalation <c>rollback</c> decision: the checkpoint to roll back to.</summary>
    public int? TargetCheckpoint { get; set; }

    public Guid? ReviewerId { get; set; }

    public string? Comment { get; set; }

    /// <summary>FR-494 (1.0.0): who decided, when it wasn't a user: <c>app:&lt;clientId&gt;</c> for a developer app's decision
    /// through the consumer API (<see cref="ReviewerId"/> is then <c>null</c>); <c>null</c> otherwise.</summary>
    public string? DecidedByActor { get; set; }

    /// <summary>FR-494: the label the app supplied with its decision (<c>decidedBy</c>, at most 200 characters), shown next
    /// to the decision; never an identity Tevrin checks.</summary>
    public string? DecidedByLabel { get; set; }

    public bool Overdue { get; set; }

    public DateTimeOffset? RemindedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>§5: the gate's redacted JSON payload, e.g. the variant labels of a <c>variant_select</c> gate; null otherwise.</summary>
    public string? Payload { get; set; }

    public uint RowVersion { get; set; }
}
