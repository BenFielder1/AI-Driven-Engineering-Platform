using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Versions;
using Tevrin.Domain.Access;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Refinement;

/// <summary>
/// FR-27: idea refinement rounds (§6 <c>/api/projects/:id/refinement</c>). Starting a round is for writers and only queues
/// the agent job; reading the state is for members.
/// </summary>
public static class RefinementEndpoints
{
    public static IEndpointRouteBuilder MapRefinementEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/projects/{id:guid}/refinement").ForSdlcProjectsOnly() // FR-442
            .WithTags("Refinement")
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/", GetRefinement)
            .WithName("GetRefinement")
            .WithSummary("The refinement state of a release version (default: the version in development, else the latest released), members: its latest project request version, its latest round with its status, and the clarifying questions of its latest completed round with any answers already given, and (FR-55) every round of the version, newest first, with the questions each asked and the answers given to them.")
            .Produces<RefinementDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithResponseDescriptions((StatusCodes.Status404NotFound, "NOT_FOUND: the project, or the release version in this project."));

        group.MapPost("/run", StartRefinement)
            .WithName("StartRefinement")
            .WithSummary("Run a refinement round (Contributor or Owner): queues the Idea Refinement agent on the idea, the current draft and the answers given (questionId of a question from the latest round, or the question text). Returns 202 with the queued round; the new draft and questions arrive with the run. 409 WRONG_PHASE, BUDGET_EXCEEDED, REFINEMENT_IN_PROGRESS.")
            .Produces<RefinementRoundDto>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithResponseDescriptions(
                (StatusCodes.Status400BadRequest, "VALIDATION: an answer is blank or too long, names an unknown questionId, has neither questionId nor question, or answers a question twice; more than 20 answers."),
                (StatusCodes.Status403Forbidden, "FORBIDDEN: Viewers can't run agents."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: the project."),
                (StatusCodes.Status409Conflict, "WRONG_PHASE (not in refinement), BUDGET_EXCEEDED (token budget used up), REFINEMENT_IN_PROGRESS (a round is queued or running), CONFLICT (a concurrent start), or FR-610 PROVIDER_NOT_CONFIGURED / MODEL_UNAVAILABLE (agents names the agent and provider or model)."));

        return app;
    }

    private static async Task<Results<Ok<RefinementDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> GetRefinement(
        Guid id,
        IProjectAccess access,
        RefinementService refinement,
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

        return TypedResults.Ok(await refinement.GetAsync(id, cancellationToken, scope.Value));
    }

    private static async Task<Results<Accepted<RefinementRoundDto>, ValidationProblem, ProblemHttpResult, StatusCodeHttpResult>> StartRefinement(
        Guid id,
        StartRefinementRequest? request,
        IProjectAccess access,
        ICurrentUser currentUser,
        RefinementService refinement,
        Infrastructure.Agents.IBuildLlmStartCheck llm,
        CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.RunAgents, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        // FR-610: an agent's own provider without a usable connection, or a retired model, refuses the start.
        if (await llm.CheckBuildAsync(id, [Domain.Sdlc.SdlcAgents.IdeaRefinement], cancellationToken) is { } refused)
        {
            return ApiProblems.FromError(refused);
        }

        var answers = request?.Answers?.Select(a => new RefinementAnswerInput(a.QuestionId, a.Question, a.Answer)).ToList();
        var started = await refinement.StartAsync(id, answers, currentUser.Actor, cancellationToken);
        if (started.IsFailure)
        {
            return started.Error!.Code == ErrorCodes.Validation ? ApiProblems.Validation(started.Error) : ApiProblems.FromError(started.Error);
        }

        return TypedResults.Accepted($"/api/projects/{id}/refinement", started.Value);
    }
}
