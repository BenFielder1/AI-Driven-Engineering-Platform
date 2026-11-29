using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Engine.Api;

/// <summary>FR-353: external outcome scores of a run (list: Viewer; score: Contributor).</summary>
public static partial class PipelineRunEndpoints
{
    private static void MapOutcomes(RouteGroupBuilder runs)
    {
        runs.MapGet("/outcomes", ListOutcomes).WithName("ListPipelineRunOutcomes")
            .WithSummary("FR-353: the run's outcome scores (FR-374: with declared and supersededAt), oldest first, optionally only those about one agent run (agentRunId) or one artifact (artifactKey, with version and variant). 400 VALIDATION for a bad filter.")
            .Produces<IReadOnlyList<OutcomeScoreDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        runs.MapPost("/outcomes", CreateOutcome).WithName("CreatePipelineRunOutcome")
            .WithSummary("FR-353: store an external outcome score for an agent run or artifact version of this run (Contributor). probability_brier scores are (prediction − value)² (§4.74). FR-374: the declared form { metric, value, observedAt?, note? } records a metric the run's definition declares; the engine resolves its target and prediction (§4.83) and supersedes the run's earlier score for it. Active and completed runs accept both. 400 VALIDATION (also an undeclared metric, or a probability_brier value other than 0 or 1), 403 FORBIDDEN, 404 NOT_FOUND for a target not in this run, 409 OUTCOME_TARGET_MISSING (no current output of the target stage, e.g. not yet run or invalidated by a rollback, or its prediction is missing or outside [0, 1]), DEFINITION_UNAVAILABLE (the run's pinned definition can't be read) or CONFLICT (recorded at the same time). A free-form body with note is 400 VALIDATION.")
            .Produces<OutcomeScoreDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<IReadOnlyList<OutcomeScoreDto>>, ProblemHttpResult>> ListOutcomes(
        Guid runId, IRunAccessPolicy access, PipelineRunReader reader, PipelineRunOutcomes outcomes, IEngineProblems problems,
        CancellationToken cancellationToken, Guid? agentRunId = null, string? artifactKey = null, int? version = null, string? variant = null)
    {
        var (run, problem) = await VisibleRunAsync(runId, access, reader, problems, cancellationToken);
        if (run is null)
        {
            return problem!;
        }

        var listed = await outcomes.ListAsync(run, agentRunId, artifactKey, version, variant, cancellationToken);
        return listed.IsFailure ? problems.FromError(listed.Error!) : TypedResults.Ok(listed.Value);
    }

    private static async Task<Results<Created<OutcomeScoreDto>, ProblemHttpResult>> CreateOutcome(
        Guid runId, CreateOutcomeScoreRequest? request, IRunControlAccess access, EngineRunControl control, PipelineRunOutcomes outcomes,
        IEngineProblems problems, CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return problems.FromError(PipelineRequests.Invalid("target", "A score body is required."));
        }

        var (run, problem) = await ControlledRunAsync(runId, RunControlAction.EditArtifacts, access, control, problems, cancellationToken);
        if (run is null)
        {
            return problem!;
        }

        var created = await outcomes.CreateAsync(run, request, access.UserId, cancellationToken);
        return created.IsFailure
            ? problems.FromError(created.Error!)
            : TypedResults.Created($"/api/pipeline-runs/{run.Id}/outcomes", created.Value);
    }
}
