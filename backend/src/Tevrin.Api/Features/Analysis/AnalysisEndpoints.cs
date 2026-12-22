using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Access;
using Tevrin.Domain.Artifacts;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Api.Features.Analysis;

/// <summary>
/// FR-180–FR-185: the Analysis phase (§6 <c>/api/projects/:id/analysis</c>). Reading is for members; re-running the Stack
/// Analyst is for writers. The profile itself is edited, approved and rejected through the generic artifact routes
/// (<c>POST /artifacts/stack_profile</c>, <c>/artifacts/:artifactId/approve|reject</c>), and the phase is left with
/// <c>POST /advance</c> (FR-185).
/// </summary>
public static class AnalysisEndpoints
{
    public static IEndpointRouteBuilder MapAnalysisEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects/{id:guid}/analysis").ForSdlcProjectsOnly() // FR-442
            .WithTags("Analysis")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/", GetAnalysis)
            .WithName("GetAnalysis")
            .WithSummary("The Analysis page of a release version (default: the project's current release version; a past version's page shows that version's summary, run and profile, read-only), members (FR-182): the Repository Analyst's summary state and, for a version that infers its stack, the Stack Analyst's run, the latest stack_profile parsed, the layers that need input, whether it can be approved (and why not), whether the project can continue to refinement, the detector's profile for \"Fill in manually\", the profile as a /api/stack/options selection, the pinned and previous compositions and the deployment state.")
            .Produces<AnalysisDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions((StatusCodes.Status404NotFound, "NOT_FOUND: the project, or the release version in this project."));

        group.MapPost("/run", RunStackAnalysis)
            .WithName("RunStackAnalysis")
            .WithSummary("Run the Stack Analyst again (Contributor or Owner, FR-180 Retry or re-run): queues it on the version's base commit; the new stack_profile draft arrives with the run. FR-645: for a version whose stackSource is recommend it asks the Stack Advisor again (Owner only). The body is optional; mode, when sent, must be the version's. 409 WRONG_PHASE, BUDGET_EXCEEDED, INVALID_STATE.")
            .Produces<StackAnalysisQueuedDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithResponseDescriptions(
                (StatusCodes.Status403Forbidden, "FORBIDDEN: Viewers can't run agents; only an Owner asks for a recommendation."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project."),
                (StatusCodes.Status400BadRequest, "VALIDATION: mode isn't infer or recommend."),
                (StatusCodes.Status409Conflict, "WRONG_PHASE (not in analysis, the version's stack was chosen, or another mode than the version's), BUDGET_EXCEEDED (token budget used up), INVALID_STATE (the Stack Analyst is queued or running), CONFLICT (a concurrent start), or FR-610 PROVIDER_NOT_CONFIGURED / MODEL_UNAVAILABLE."));

        return app;
    }

    private static async Task<Results<Ok<AnalysisDto>, ProblemHttpResult, StatusCodeHttpResult>> GetAnalysis(
        Guid id,
        IProjectAccess access,
        AnalysisService analysis,
        CancellationToken cancellationToken,
        Guid? releaseVersionId = null)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var result = await analysis.GetAsync(id, cancellationToken, releaseVersionId);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : ApiProblems.FromError(result.Error!);
    }

    private static async Task<Results<Accepted<StackAnalysisQueuedDto>, ProblemHttpResult, StatusCodeHttpResult>> RunStackAnalysis(
        Guid id,
        RunStackAnalysisRequest? request,
        IProjectAccess access,
        ICurrentUser currentUser,
        AnalysisService analysis,
        Infrastructure.Agents.IBuildLlmStartCheck llm,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.RunAgents, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        if (request?.Mode == StackSource.Manual)
        {
            return ApiProblems.FromError(new DomainError(ErrorCodes.Validation, "The mode is invalid.") { Details = ["mode: must be infer or recommend."] });
        }

        // FR-645: a recommendation is the Owner's to ask for (they approve it, and their connections shape it).
        var source = await analysis.SourceAsync(id, cancellationToken);
        if ((request?.Mode ?? source) == StackSource.Recommend)
        {
            var owner = await access.CheckAsync(id, ProjectAction.DecideArtifact, cancellationToken);
            if (owner.IsFailure)
            {
                return ApiProblems.FromError(owner.Error!);
            }
        }

        // FR-610: the agent's own provider must have a usable connection, and its model mustn't be retired.
        if (await llm.CheckBuildAsync(id, [SdlcArtifactRules.StackProfileAgent(source)], cancellationToken) is { } refused)
        {
            return ApiProblems.FromError(refused);
        }

        var queued = await analysis.RunAsync(id, request?.Mode, currentUser.Actor, cancellationToken);
        return queued.IsSuccess
            ? TypedResults.Accepted($"/api/projects/{id}/analysis", queued.Value)
            : ApiProblems.FromError(queued.Error!);
    }
}
