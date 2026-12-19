using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Engine.Api;

public static partial class PipelineRunEndpoints
{
    /// <summary>FR-611, FR-612 (1.1.0): reads across a project's runs (one request where a page would ask once per run).</summary>
    private static void MapProjectReads(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/projects/{id:guid}/pipeline-gates", ListProjectGates)
            .WithTags("Pipeline runs")
            .RequireAuthorization()
            .WithName("ListProjectPipelineGates")
            .WithSummary("FR-611: the gates of every run of the project, and its gates recorded before runs were linked (shown on their release version's run), newest first, optionally of one status, at most limit (1-500, default 200) (project viewer). FR-500: without the pack's content where the caller may not read it. 400 VALIDATION for a bad status or limit.")
            .Produces<IReadOnlyList<PipelineGateDto>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGet("/api/agent-runs/{agentRunId:guid}", GetAgentRunById)
            .WithTags("Pipeline runs")
            .RequireAuthorization()
            .WithName("GetAgentRun")
            .WithSummary("FR-612: an agent run by its id alone, as GetPipelineRunAgentRun returns it (run.runId names its pipeline run) (viewer of its project). FR-500: without the output, feedback and tool calls where the caller may not read the pack's content. 404 NOT_FOUND for an unknown agent run, one with no run, or one of a project the caller can't see.")
            .Produces<PipelineAgentRunDetailDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<Results<Ok<IReadOnlyList<PipelineGateDto>>, ProblemHttpResult>> ListProjectGates(
        Guid id, IRunAccessPolicy access, PipelineProjectReads reads, IEngineProblems problems, CancellationToken cancellationToken,
        string? status = null, int? limit = null)
    {
        if (await access.CheckViewAsync(id, cancellationToken) is { } denied)
        {
            return problems.FromError(denied);
        }

        GateStatus? wanted = null;
        if (status is not null)
        {
            if (!EnumStrings.TryParse<GateStatus>(status, out var parsed))
            {
                return problems.FromError(PipelineRequests.Invalid("status", $"status must be one of {string.Join(", ", EnumStrings.Values<GateStatus>())}."));
            }

            wanted = parsed;
        }

        var size = limit ?? PipelineProjectReads.DefaultGates;
        if (size is < 1 or > PipelineProjectReads.MaxGates)
        {
            return problems.FromError(PipelineRequests.Invalid("limit", $"limit must be between 1 and {PipelineProjectReads.MaxGates}."));
        }

        var gates = await reads.GatesAsync(id, wanted, size, cancellationToken);
        return TypedResults.Ok<IReadOnlyList<PipelineGateDto>>(
            await access.CanReadPackContentAsync(id, cancellationToken) ? gates : [.. gates.Select(PackContentRedaction.Gate)]);
    }

    private static async Task<Results<Ok<PipelineAgentRunDetailDto>, ProblemHttpResult>> GetAgentRunById(
        Guid agentRunId, IRunAccessPolicy access, PipelineProjectReads reads, IEngineProblems problems, CancellationToken cancellationToken)
    {
        var notFound = new DomainError(EngineErrorCodes.NotFound, "The agent run was not found.");
        if (await reads.RunOfAgentRunAsync(agentRunId, cancellationToken) is not { } found)
        {
            return problems.FromError(notFound);
        }

        // Someone who can't see the project learns nothing about the agent run (404, as for an unknown id).
        if (await access.CheckViewAsync(found.ProjectId, cancellationToken) is not null
            || await reads.AgentRunAsync(found.Run, agentRunId, cancellationToken) is not { } detail)
        {
            return problems.FromError(notFound);
        }

        return TypedResults.Ok(await access.CanReadPackContentAsync(found.ProjectId, cancellationToken) ? detail : PackContentRedaction.AgentRun(detail));
    }
}
