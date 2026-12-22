using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Features.Versions;
using Tevrin.Domain.Access;
using Tevrin.Domain.Artifacts;
using Tevrin.Domain.Common;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Artifacts;

/// <summary>
/// FR-16–FR-21: versioned artifacts (§6 <c>/api/projects/:id/artifacts</c>). Reads are for members and re-check the
/// content hash (FR-20); creating a draft is for writers (FR-18); approving and rejecting are for Owners (FR-17).
/// The <c>type</c> route value is the wire name (<c>project_request</c>, <c>technical_specification</c>,
/// <c>implementation_plan</c>, <c>optimization_plan</c>).
/// </summary>
public static class ArtifactEndpoints
{
    public static IEndpointRouteBuilder MapArtifactEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects/{id:guid}/artifacts").ForSdlcProjectsOnly() // FR-442
            .WithTags("Artifacts")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/", ListLatestArtifacts)
            .WithName("ListLatestArtifacts")
            .WithSummary("The latest version of each artifact type that exists in a release version (default: the version in development, else the latest released), without content (members, FR-59).")
            .Produces<IReadOnlyList<ArtifactSummaryDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions((StatusCodes.Status404NotFound, "NOT_FOUND: the project."));

        group.MapGet("/{type}/latest", GetLatestArtifact)
            .WithName("GetLatestArtifact")
            .WithSummary("The highest version of an artifact type in a release version (default: the version in development, else the latest released), with content and integrity (members).")
            .Produces<ArtifactDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: unknown artifact type."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project, or no version of this type exists."));

        group.MapGet("/{type}/history", GetArtifactHistory)
            .WithName("GetArtifactHistory")
            .WithSummary("Every version of an artifact type in a release version (default: the version in development, else the latest released), newest first, without content (members). With allReleaseVersions=true, every version of the type across all release versions (each with its releaseVersion), for diffs across release versions (FR-59).")
            .Produces<IReadOnlyList<ArtifactSummaryDto>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: unknown artifact type."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project."));

        group.MapGet("/{type}/versions/{version:int}", GetArtifactVersion)
            .WithName("GetArtifactVersion")
            .WithSummary("One version of an artifact type, with content and integrity (members).")
            .Produces<ArtifactDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: unknown artifact type or version below 1."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project or version."));

        group.MapGet("/{type}/diff", GetArtifactDiff)
            .WithName("GetArtifactDiff")
            .WithSummary("Line diff between two versions of an artifact type: unified text plus a structured line list for side-by-side rendering (members).")
            .Produces<ArtifactDiffDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: unknown artifact type, from/to missing or below 1, or the versions have more than 100,000 lines together."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project, or either version."));

        group.MapPost("/{type}", CreateArtifactDraft)
            .WithName("CreateArtifactDraft")
            .WithSummary("Save edited Markdown as a new draft version (Contributor or Owner): version = latest + 1, parent = latest; an open draft of the type becomes superseded. With baseVersion, 409 CONFLICT unless it is still the latest version. 409 WRONG_PHASE.")
            .Produces<ArtifactDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: unknown artifact type, or empty or too long content; for a stack_profile (FR-183), an unreadable tevrin-stack-profile (or aide-stack-profile) block, options outside the catalog, FR-119 paths, or layer paths and cited files missing at the base commit (errors: field → messages). INVALID_PLAN: a plan draft whose tevrin-plan (or aide-plan) block is missing, repeated or invalid, or that does not read back to the same steps once rendered (details: every reason)."),
                (StatusCodes.Status403Forbidden, "FORBIDDEN: Viewers can't create drafts."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project."),
                (StatusCodes.Status409Conflict, "WRONG_PHASE: the type can't be edited in the current phase; CONFLICT: baseVersion is no longer the latest version (details: latestVersion), or a concurrent save."));

        group.MapPost("/{type}/versions/{version:int}/restore", RestoreArtifactVersion)
            .WithName("RestoreArtifactVersion")
            .WithSummary("Restore an older version (Contributor or Owner, FR-58): creates a new draft with that version's content and hash (version = latest + 1, parent = latest, restoredFromVersion = the chosen version), which then follows the normal approval rules. Only in the phase that produces the type, in the release version in development, while not releasing, for a non-corrupted version of that release version.")
            .Produces<ArtifactDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: unknown artifact type, version below 1, or the version is already the latest of its type."),
                (StatusCodes.Status403Forbidden, "FORBIDDEN: Viewers can't restore versions."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project or version."),
                (StatusCodes.Status409Conflict, "RESTORE_NOT_ALLOWED (reason: stage_completed, stage_not_reached, other_release_version, corrupted or releasing) or CONFLICT (a concurrent save)."));

        group.MapPost("/{artifactId:guid}/approve", ApproveArtifact)
            .WithName("ApproveArtifact")
            .WithSummary("Approve a draft (Owner): records approver and time, sets locked and applies the invalidation cascade (§4.4). Approving an already locked artifact is a no-op. 409 ARTIFACT_NOT_DRAFT. A stack_profile (FR-183) also pins its composition (with catalog version and hash) and stack packs in the same transaction; with generalist: true it is locked with no composition (FR-181).")
            .Produces<ArtifactDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION (generalist on another type; a stack_profile that can't be read). INVALID_PLAN: a plan whose tevrin-plan (or aide-plan) block is invalid, or whose steps declare more files than the project's current max files per step (details: every reason). STACK_INCOMPATIBLE (violations) or VCS_MISMATCH: a stack_profile whose layers and hosts fail the PUT /stack rules (FR-183)."),
                (StatusCodes.Status403Forbidden, "FORBIDDEN: only Owners approve artifacts."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project or artifact."),
                (StatusCodes.Status409Conflict, "ARTIFACT_NOT_DRAFT (rejected, superseded, invalidated or corrupted, or created after the version the project was rolled back to), ARTIFACT_LOCKED or CONFLICT. STACK_PROFILE_INCOMPLETE: a stack_profile with unresolved layers (details: the layers); WRONG_PHASE: a stack_profile outside analysis. FR-610 PROVIDER_NOT_CONFIGURED / MODEL_UNAVAILABLE: an optimization_plan whose execution agents can't run."));

        group.MapPost("/{artifactId:guid}/reject", RejectArtifact)
            .WithName("RejectArtifact")
            .WithSummary("Reject a draft (Owner): records the comment and re-runs the producing agent with it (not for human-edited drafts; FR-183: a stack_profile always re-runs the Stack Analyst, a human edit included, with the rejected draft as context). 409 ARTIFACT_NOT_DRAFT, ARTIFACT_LOCKED.")
            .Produces<ArtifactDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: comment too long."),
                (StatusCodes.Status403Forbidden, "FORBIDDEN: only Owners reject artifacts."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project or artifact."),
                (StatusCodes.Status409Conflict, "ARTIFACT_NOT_DRAFT, ARTIFACT_LOCKED, CONFLICT, or FR-610 PROVIDER_NOT_CONFIGURED / MODEL_UNAVAILABLE (the agent that re-runs can't run)."));

        return app;
    }

    private static async Task<Results<Ok<IReadOnlyList<ArtifactSummaryDto>>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> ListLatestArtifacts(
        Guid id,
        IProjectAccess access,
        ArtifactReader reader,
        TevrinDbContext db,
        CancellationToken cancellationToken,
        Guid? releaseVersionId = null)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var scope = await ReleaseVersionScope.ResolveAsync(db, id, releaseVersionId, cancellationToken);
        if (scope.IsFailure)
        {
            return ApiProblems.FromError(scope.Error!);
        }

        return TypedResults.Ok(await reader.ListLatestAsync(id, scope.Value, cancellationToken));
    }

    private static async Task<Results<Ok<ArtifactDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetLatestArtifact(
        Guid id,
        [WireEnum(typeof(SdlcArtifacts))] string type,
        IProjectAccess access,
        ArtifactReader reader,
        TevrinDbContext db,
        CancellationToken cancellationToken,
        Guid? releaseVersionId = null)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var scope = await ReleaseVersionScope.ResolveAsync(db, id, releaseVersionId, cancellationToken);
        if (scope.IsFailure)
        {
            return ApiProblems.FromError(scope.Error!);
        }

        var artifactType = SdlcArtifacts.Parse(type);
        return await reader.LatestAsync(id, artifactType, scope.Value, cancellationToken) is { } artifact
            ? TypedResults.Ok(artifact)
            : ApiProblems.NotFound($"No version of the {type} exists yet.");
    }

    private static async Task<Results<Ok<IReadOnlyList<ArtifactSummaryDto>>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetArtifactHistory(
        Guid id,
        [WireEnum(typeof(SdlcArtifacts))] string type,
        IProjectAccess access,
        ArtifactReader reader,
        TevrinDbContext db,
        CancellationToken cancellationToken,
        Guid? releaseVersionId = null,
        bool allReleaseVersions = false)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var scope = await ReleaseVersionScope.ResolveAsync(db, id, releaseVersionId, cancellationToken);
        if (scope.IsFailure)
        {
            return ApiProblems.FromError(scope.Error!);
        }

        var artifactType = SdlcArtifacts.Parse(type);
        return TypedResults.Ok(allReleaseVersions
            ? await reader.HistoryAcrossReleaseVersionsAsync(id, artifactType, cancellationToken)
            : await reader.HistoryAsync(id, artifactType, scope.Value, cancellationToken));
    }

    private static async Task<Results<Ok<ArtifactDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetArtifactVersion(
        Guid id,
        [WireEnum(typeof(SdlcArtifacts))] string type,
        [Range(1, int.MaxValue)] int version,
        IProjectAccess access,
        ArtifactReader reader,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        return await reader.VersionAsync(id, SdlcArtifacts.Parse(type), version, cancellationToken) is { } artifact
            ? TypedResults.Ok(artifact)
            : ApiProblems.NotFound($"Version {version} of the {type} was not found.");
    }

    private static async Task<Results<Ok<ArtifactDiffDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetArtifactDiff(
        Guid id,
        [WireEnum(typeof(SdlcArtifacts))] string type,
        [Range(1, int.MaxValue)] int from,
        [Range(1, int.MaxValue)] int to,
        IProjectAccess access,
        ArtifactReader reader,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var diff = await reader.DiffAsync(id, SdlcArtifacts.Parse(type), from, to, cancellationToken);
        if (diff.IsSuccess)
        {
            return TypedResults.Ok(diff.Value);
        }

        return diff.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(diff.Error) : ApiProblems.FromError(diff.Error);
    }

    private static async Task<Results<Created<ArtifactDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> CreateArtifactDraft(
        Guid id,
        [WireEnum(typeof(SdlcArtifacts))] string type,
        CreateArtifactDraftRequest request,
        IProjectAccess access,
        ICurrentUser currentUser,
        ArtifactService service,
        ArtifactReader reader,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.CreateDraft, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        if (string.IsNullOrWhiteSpace(request.Content))
        {
            return ApiProblems.Validation(new Dictionary<string, string[]> { ["content"] = ["The content can't be empty."] });
        }

        var created = await service.CreateDraftAsync(
            id, SdlcArtifacts.Parse(type), request.Content, request.BaseVersion, currentUser.RequiredUserId, currentUser.Actor, cancellationToken);
        if (created.IsFailure)
        {
            // FR-183: a stack_profile edit's field errors ("layers.backend.option": …) as a VALIDATION errors map.
            return created.Error!.Code == ErrorCodes.Validation && created.Error.Details.Count > 0
                ? ApiProblems.Validation(created.Error)
                : ApiProblems.FromError(created.Error);
        }

        var dto = await reader.ToDtoAsync(created.Value, cancellationToken);
        return TypedResults.Created($"/api/projects/{id}/artifacts/{type}/versions/{dto.Version}", dto);
    }

    /// <summary>FR-58: writers only; <see cref="ArtifactService.RestoreAsync"/> decides and writes.</summary>
    private static async Task<Results<Created<ArtifactDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> RestoreArtifactVersion(
        Guid id,
        [WireEnum(typeof(SdlcArtifacts))] string type,
        [Range(1, int.MaxValue)] int version,
        IProjectAccess access,
        ICurrentUser currentUser,
        ArtifactService service,
        ArtifactReader reader,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.CreateDraft, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var restored = await service.RestoreAsync(id, SdlcArtifacts.Parse(type), version, currentUser.RequiredUserId, currentUser.Actor, cancellationToken);
        if (restored.IsFailure)
        {
            return restored.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(restored.Error) : ApiProblems.FromError(restored.Error);
        }

        var dto = await reader.ToDtoAsync(restored.Value, cancellationToken);
        return TypedResults.Created($"/api/projects/{id}/artifacts/{type}/versions/{dto.Version}", dto);
    }

    private static async Task<Results<Ok<ArtifactDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> ApproveArtifact(
        Guid id,
        Guid artifactId,
        DecideArtifactRequest? request,
        IProjectAccess access,
        ICurrentUser currentUser,
        ArtifactService service,
        ArtifactReader reader,
        Infrastructure.Agents.IBuildLlmStartCheck llm,
        Infrastructure.Persistence.TevrinDbContext db,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.DecideArtifact, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        // FR-610: approving a review's optimisation plan re-enters execution (the code generator, then a review).
        if (await StartCheckAsync(db, llm, id, artifactId, type => type == SdlcArtifacts.OptimizationPlan ? [SdlcAgents.CodeGenerator, SdlcAgents.CodeReview] : [], cancellationToken) is { } refused)
        {
            return ApiProblems.FromError(refused);
        }

        var approved = await service.ApproveAsync(id, artifactId, request?.Comment, currentUser.RequiredUserId, currentUser.Actor, cancellationToken, request?.Generalist);
        if (approved.IsSuccess)
        {
            return TypedResults.Ok(await reader.ToDtoAsync(approved.Value, cancellationToken));
        }

        return approved.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(approved.Error) : ApiProblems.FromError(approved.Error);
    }

    private static async Task<Results<Ok<ArtifactDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> RejectArtifact(
        Guid id,
        Guid artifactId,
        DecideArtifactRequest? request,
        IProjectAccess access,
        ICurrentUser currentUser,
        ArtifactService service,
        ArtifactReader reader,
        Infrastructure.Agents.IBuildLlmStartCheck llm,
        Infrastructure.Persistence.TevrinDbContext db,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.DecideArtifact, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        // FR-610: the producing agent re-runs with the comment.
        if (await StartCheckAsync(db, llm, id, artifactId, RerunAgents, cancellationToken, agentAuthoredOnly: true) is { } refused)
        {
            return ApiProblems.FromError(refused);
        }

        var rejected = await service.RejectAsync(id, artifactId, request?.Comment, currentUser.Actor, cancellationToken);
        return rejected.IsSuccess
            ? TypedResults.Ok(await reader.ToDtoAsync(rejected.Value, cancellationToken))
            : ApiProblems.FromError(rejected.Error!);
    }

    /// <summary>FR-610: the start check of the agents a decision on the artifact starts (<paramref name="agentsOf"/> its
    /// type), or <c>null</c> (none, or an unknown artifact: the service reports it).</summary>
    private static async Task<Engine.Domain.Common.DomainError?> StartCheckAsync(
        Infrastructure.Persistence.TevrinDbContext db,
        Infrastructure.Agents.IBuildLlmStartCheck llm,
        Guid projectId,
        Guid artifactId,
        Func<string, IReadOnlyList<string>> agentsOf,
        CancellationToken cancellationToken,
        bool agentAuthoredOnly = false)
    {
        var draft = await db.Artifacts.AsNoTracking()
            .Where(a => a.Id == artifactId && a.ProjectId == projectId && a.Status == Engine.Domain.Artifacts.ArtifactStatus.Draft)
            .Select(a => new { a.Type, a.ReleaseVersionId, Authored = a.AgentRunId != null })
            .FirstOrDefaultAsync(cancellationToken);
        var agents = draft is null || (agentAuthoredOnly && !draft.Authored && draft.Type != SdlcArtifacts.StackProfile) ? [] : agentsOf(draft.Type);
        if (draft?.Type == SdlcArtifacts.StackProfile && agents.Contains(Domain.Sdlc.SdlcAgents.StackAnalyst))
        {
            agents = [SdlcArtifactRules.StackProfileAgent(await db.StackSourceAsync(draft.ReleaseVersionId, cancellationToken))]; // FR-642
        }

        return agents.Count == 0 ? null : await llm.CheckBuildAsync(projectId, agents, cancellationToken);
    }

    /// <summary>The agent a rejected draft of <paramref name="type"/> re-runs (none for a type no agent produces).</summary>
    private static IReadOnlyList<string> RerunAgents(string type) =>
        type is SdlcArtifacts.ProjectRequest or SdlcArtifacts.TechnicalSpecification or SdlcArtifacts.ImplementationPlan
            or SdlcArtifacts.OptimizationPlan or SdlcArtifacts.StackProfile && SdlcArtifactRules.RerunAgent(type) is { } agent
            ? [agent]
            : [];
}
