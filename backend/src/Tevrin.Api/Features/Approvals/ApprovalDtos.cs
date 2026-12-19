using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Tevrin.Api.Features.Gates;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Api.Features.Approvals;

/// <summary>
/// The state of a one-click approval link (FR-48). A 200 from <c>GetApprovalLink</c> carries <c>valid</c> (the link can
/// be confirmed) or <c>gate_closed</c> (the gate was decided or cancelled elsewhere; confirming answers
/// <c>GATE_NOT_PENDING</c>). <c>expired</c> and <c>used</c> name the states behind <c>LINK_EXPIRED</c> (410) and
/// <c>LINK_USED</c> (409), which are returned as ProblemDetails.
/// </summary>
public enum ApprovalLinkStatus
{
    [JsonStringEnumMemberName("valid")]
    Valid = 0,

    [JsonStringEnumMemberName("expired")]
    Expired = 1,

    [JsonStringEnumMemberName("used")]
    Used = 2,

    [JsonStringEnumMemberName("gate_closed")]
    GateClosed = 3,
}

/// <summary>The artifact a gate approves (spec and plan gates); <c>title</c> is its first heading, when it has one.</summary>
public sealed record ApprovalArtifactSummaryDto([WireEnum(typeof(SdlcArtifacts))] string Type, int Version, string? Title);

/// <summary>
/// What the approval confirmation page shows (FR-48): the gate, its project, the decision the link carries and, for a
/// Build project's spec and plan gates, the gated artifact. FR-613 (1.1.0): links exist for the SDLC's spec_approval,
/// plan_approval and pre_release gates and for every pack's stage entry gates, in Build, engine and app projects, so
/// <c>gateType</c> is any gate key (the SDLC's or a pack's) and <c>gateTitle</c> its title. <c>runId</c> is the gate's run
/// (<c>null</c> only for a gate recorded before runs), <c>projectKind</c> the project's kind, and <c>pagePath</c> the page
/// the gate is shown on (a Build project's page, an engine project's run page, or the app's run page).
/// </summary>
public sealed record ApprovalLinkViewDto(
    Guid GateId,
    Guid ProjectId,
    string ProjectName,
    string GateType,
    ApprovalLinkDecision Decision,
    ApprovalArtifactSummaryDto? ArtifactSummary,
    DateTimeOffset ExpiresAt,
    ApprovalLinkStatus Status,
    string GateTitle,
    Guid? RunId,
    ProjectKind ProjectKind,
    string PagePath);

/// <summary>Confirms the decision of a one-click approval link; <c>comment</c> is optional (feedback on reject).</summary>
public sealed record ConfirmApprovalLinkRequest
{
    [MaxLength(GateLimits.CommentMaxLength)]
    public string? Comment { get; init; }
}
