using Tevrin.Domain.Access;
using Tevrin.Domain.Lifecycle;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Api.Features.Projects;

/// <summary>
/// A row of the projects list (FR-6, FR-62). <c>myRole</c> is <c>null</c> for an Admin who isn't a member;
/// <c>releasedVersion</c> / <c>developmentVersion</c> are the two version badges (<c>null</c> when not released / nothing in
/// development); <c>checkpoint</c> was <c>projectVersion</c> (D-V2-11); <c>presetId</c>/<c>presetName</c>/<c>presetVersion</c>
/// are history (FR-129: the retired preset the current version was migrated from; <c>null</c>: none); <c>stackPacks</c> the pack ids of the current version's
/// stack composition (FR-117, the <c>pack</c> filter; empty: no stack).
/// </summary>
public sealed record ProjectSummaryDto(
    Guid Id,
    string Name,
    string Slug,
    Phase CurrentPhase,
    ProjectStatus Status,
    int Checkpoint,
    string? ReleasedVersion,
    string? DevelopmentVersion,
    ApprovalMode ApprovalMode,
    ProjectRole? MyRole,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? PresetId,
    string? PresetName,
    string? PresetVersion,
    IReadOnlyList<string> StackPacks)
{
    /// <summary>FR-440: <c>sdlc</c> or <c>engine</c> (the list's <c>kind</c> filter).</summary>
    public required ProjectKind Kind { get; init; }

    public string? Description { get; init; }

    /// <summary>FR-445: the pack an engine project runs (the pack-source filter); <c>null</c> for SDLC projects.</summary>
    public ProjectPackDto? Pack { get; init; }

    /// <summary>
    /// FR-445: the project's pending gates, counted as the KPI row's <c>awaitingGates</c> is: an SDLC project's gates on its
    /// release versions, an engine project's on its pipeline runs.
    /// </summary>
    public required int PendingGates { get; init; }
}

/// <summary>
/// §7.2: the projects-list KPI row, over the projects matching the list's filters. <c>active</c>: not <c>released</c> (any
/// phase, including rolled back); <c>inReview</c>: status <c>reviewing</c>; <c>awaitingGates</c>: pending gates across
/// those projects; <c>released</c>: status <c>released</c>; <c>total</c>: the projects counted.
/// </summary>
public sealed record ProjectKpisDto(int Total, int Active, int InReview, int AwaitingGates, int Released);

/// <summary>Sort keys of the projects list (FR-6).</summary>
public enum ProjectSortBy
{
    Created = 0,
    Updated = 1,
    Name = 2,
}

public enum SortOrder
{
    Asc = 0,
    Desc = 1,
}
