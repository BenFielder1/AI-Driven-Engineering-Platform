using System.Text.Json;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Platform.Runs;

namespace Tevrin.ConsumerApi.Runs;

/// <summary>
/// FR-492: start a run. <c>pipeline</c> is a pipeline id from <c>GET /v1/workflows/{slug}</c>; <c>inputs</c> are the input
/// artifacts by key (each checked against its JSON Schema); <c>approvalMode</c> one the pipeline offers; <c>subject</c> the
/// app's own label for whose run it is (<c>^[A-Za-z0-9._:@-]{1,128}$</c>, default <c>default</c>, §4.112); <c>version</c> a
/// published version (default: the latest).
/// </summary>
public sealed record StartRunRequest(
    string? Pipeline,
    Dictionary<string, JsonElement>? Inputs,
    ApprovalMode? ApprovalMode,
    string? Subject,
    string? Version);

/// <summary>
/// FR-492, FR-493: a run of an app. <c>workflow</c> is the pack's slug, <c>pipeline</c> the public pipeline id,
/// <c>version</c> the pack version the run pins (<c>null</c> for an official pack, which runs at the product version),
/// <c>subject</c> its workspace's subject. <c>status</c> is the engine's (<c>active</c>, <c>running</c>,
/// <c>waiting_on_gate</c>, <c>waiting_on_input</c>, <c>completed</c>, <c>failed</c>, <c>cancelled</c>).
/// </summary>
public sealed record ConsumerRunDto(
    Guid Id,
    string Workflow,
    string Pipeline,
    string? Version,
    string Subject,
    GenericRunStatus Status,
    string PackStatus,
    string CurrentStage,
    int Checkpoint,
    ApprovalMode ApprovalMode,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt)
{
    public static ConsumerRunDto From(AppRunView run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return new(run.Id, run.Slug, run.PipelineId, run.Version, run.Subject, run.Status, run.PackStatus, run.CurrentStage, run.Checkpoint,
            run.ApprovalMode, run.StartedAt, run.CompletedAt);
    }
}

/// <summary>FR-493: a page of runs, newest first; pass <c>nextCursor</c> as <c>?cursor=</c> for the next.</summary>
public sealed record ConsumerRunListDto(IReadOnlyList<ConsumerRunDto> Items, string? NextCursor);

/// <summary>FR-494: approve or reject a gate. <c>choice</c> is the variant (<c>v1</c>…) of a <c>variant_select</c> gate;
/// <c>decidedBy</c> the app's own label for who decided (at most 200 characters), recorded with the actor
/// <c>app:&lt;clientId&gt;</c>.</summary>
public sealed record DecideGateRequest(string? Comment, string? Choice, string? DecidedBy);

/// <summary>FR-494: the value of an input the run is waiting on, checked against the artifact's JSON Schema.</summary>
public sealed record SubmitRunInputRequest(JsonElement Value);

/// <summary>
/// FR-493, FR-494: a gate of the run, the engine's without host-only fields (project, reviewer) and without the pack's
/// request details: a tool call's arguments, an external handler's name and the external request body it would send
/// (<c>payload.payload</c>). <c>decidedBy</c> is the actor (<c>app:&lt;clientId&gt;</c> when an app decided) and <c>decidedByLabel</c> the
/// app's label; a gate a person decided in Tevrin has <c>decidedBy</c> <c>user</c>.
/// </summary>
public sealed record ConsumerGateDto(
    Guid Id,
    Guid RunId,
    string Type,
    string Title,
    string? StageId,
    GateStatus Status,
    string? ArtifactKey,
    int? ArtifactVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    string? DecidedBy,
    string? DecidedByLabel,
    string? Comment,
    bool Overdue,
    PipelineGatePayloadDto? Payload)
{
    public static ConsumerGateDto From(PipelineGateDto gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        var decidedBy = gate.DecidedByActor ?? (gate.DecidedByUserId is null ? null : "user");
        return new(gate.Id, gate.RunId, gate.Type, gate.Title, gate.StageId, gate.Status, gate.ArtifactKey, gate.ArtifactVersion, gate.CreatedAt,
            gate.DecidedAt, decidedBy, gate.DecidedByLabel, gate.Comment, gate.Overdue, gate.Payload is null ? null : gate.Payload with { Arguments = null, Handler = null, Payload = null });
    }
}
