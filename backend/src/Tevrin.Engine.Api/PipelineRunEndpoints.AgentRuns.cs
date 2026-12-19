using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Api;

public static partial class PipelineRunEndpoints
{
    /// <summary>FR-612 (1.1.0): a run's agent runs, for the Agent runs page of every project (Viewer).</summary>
    private static void MapAgentRuns(RouteGroupBuilder runs)
    {
        runs.MapGet("/agent-runs", ListAgentRuns).WithName("ListPipelineRunAgentRuns")
            .WithSummary("FR-612: the run's agent runs, newest first, paged (page from 1, limit 1-100, default 20), optionally of one agent; with tokens, usage and cost, the connection that paid and the checkpoint (project viewer). FR-500: feedback only where the caller may read the run's pack content, else errors as their code. 400 VALIDATION for a bad agent key, page or limit.")
            .Produces<PipelineAgentRunPageDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest);
        runs.MapGet("/agent-runs/{agentRunId:guid}", GetAgentRun).WithName("GetPipelineRunAgentRun")
            .WithSummary("FR-612: one agent run of the run with its output (cut at 200,000 characters), tool calls and warnings (project viewer). FR-500: without the output, feedback and tool calls, and errors only as their code, where the caller may not read the run's pack content. 404 NOT_FOUND for an agent run of another run.")
            .Produces<PipelineAgentRunDetailDto>();
    }

    private static async Task<Results<Ok<PipelineAgentRunPageDto>, ProblemHttpResult>> ListAgentRuns(
        Guid runId, IRunAccessPolicy access, PipelineRunReader reader, PipelineAgentRunReader agentRuns, IEngineProblems problems,
        CancellationToken cancellationToken, string? agent = null, int? page = null, int? limit = null)
    {
        var (run, problem) = await VisibleRunAsync(runId, access, reader, problems, cancellationToken);
        if (run is null)
        {
            return problem!;
        }

        if (agent is not null && !AgentKey().IsMatch(agent))
        {
            return problems.FromError(PipelineRequests.Invalid("agent", "agent must be an agent key (lowercase letters, digits, _ . -; at most 64 characters)."));
        }

        var number = page ?? 1;
        if (number < 1)
        {
            return problems.FromError(PipelineRequests.Invalid("page", "page must be 1 or more."));
        }

        var size = limit ?? PipelineAgentRunReader.DefaultLimit;
        if (size is < 1 or > PipelineAgentRunReader.MaxLimit)
        {
            return problems.FromError(PipelineRequests.Invalid("limit", $"limit must be between 1 and {PipelineAgentRunReader.MaxLimit}."));
        }

        var result = await agentRuns.PageAsync(run, agent, number, size, cancellationToken);
        return TypedResults.Ok(await access.CanReadPackContentAsync(run.ProjectId, cancellationToken) ? result : PackContentRedaction.AgentRuns(result));
    }

    private static async Task<Results<Ok<PipelineAgentRunDetailDto>, ProblemHttpResult>> GetAgentRun(
        Guid runId, Guid agentRunId, IRunAccessPolicy access, PipelineRunReader reader, PipelineAgentRunReader agentRuns,
        IEngineProblems problems, CancellationToken cancellationToken)
    {
        var (run, problem) = await VisibleRunAsync(runId, access, reader, problems, cancellationToken);
        if (run is null)
        {
            return problem!;
        }

        if (await agentRuns.FindAsync(run, agentRunId, cancellationToken) is not { } detail)
        {
            return problems.FromError(new DomainError(EngineErrorCodes.NotFound, "The agent run was not found in this run."));
        }

        return TypedResults.Ok(await access.CanReadPackContentAsync(run.ProjectId, cancellationToken) ? detail : PackContentRedaction.AgentRun(detail));
    }

    /// <summary>An agent key as definitions write them (the SDLC's <c>spec_generator</c>, a pack's <c>coach.planner</c>).</summary>
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.\-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex AgentKey();
}
