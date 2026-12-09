using System.Text.Json;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Platform.Runs;

/// <summary>FR-492: the caller of an app run operation: the app (with its owner) and the pack its route names.</summary>
public sealed record AppRunCaller(Guid AppId, string ClientId, Guid OwnerUserId, Guid PackId, string Slug)
{
    /// <summary>FR-494: the audit actor, <c>app:&lt;clientId&gt;</c>.</summary>
    public string Actor => Domain.Runs.AppRunRules.Actor(ClientId);
}

/// <summary>FR-492: <c>POST /v1/workflows/{slug}/runs</c>'s body, read, with its <c>Idempotency-Key</c> and the SHA-256 of
/// its raw bytes.</summary>
public sealed record AppRunStartRequest(
    string? Pipeline,
    IReadOnlyDictionary<string, JsonElement>? Inputs,
    ApprovalMode? ApprovalMode,
    string? Subject,
    string? Version,
    string? IdempotencyKey,
    string RequestHash);

/// <summary>FR-492, FR-493, FR-500: one app run as the consumer API and the owner's runs page list it. <see cref="PipelineId"/>
/// is the public id (<c>&lt;slug&gt;.&lt;key&gt;</c> for a user pack, D-1.0.0-60); <see cref="Version"/> the pack version the
/// run pins (an official pack's: the product version it started on).</summary>
public sealed record AppRunView(
    Guid Id,
    Guid AppId,
    Guid WorkspaceId,
    Guid ProjectId,
    string Slug,
    string PipelineId,
    string? Version,
    string Subject,
    GenericRunStatus Status,
    string PackStatus,
    string CurrentStage,
    int Checkpoint,
    ApprovalMode ApprovalMode,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt);

/// <summary>FR-492: a started (201) or replayed (200, <c>Idempotency-Replayed: true</c>) run.</summary>
public sealed record AppRunStartResult(AppRunView Run, bool Replayed);

/// <summary>FR-500: one of an app's workspaces, with its run count.</summary>
public sealed record AppWorkspaceView(Guid Id, Guid PackId, string Slug, string Subject, Guid ProjectId, string ProjectName, int Runs, DateTimeOffset CreatedAt);

/// <summary>FR-493, FR-500: the filters of a run list. <see cref="Pipeline"/> is the public pipeline id.</summary>
public sealed record AppRunFilter
{
    public Guid? PackId { get; init; }

    public string? Subject { get; init; }

    public GenericRunStatus? Status { get; init; }

    public string? Pipeline { get; init; }

    public string? Version { get; init; }

    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }
}

/// <summary>A page of runs, newest first; <see cref="NextCursor"/> continues it.</summary>
public sealed record AppRunPage(IReadOnlyList<AppRunView> Items, string? NextCursor);
