using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Api;

public static partial class PipelineRunEndpoints
{
    private static async Task<Results<Ok<IReadOnlyList<PipelineGateDto>>, ProblemHttpResult>> ListGates(
        Guid runId, IRunAccessPolicy access, PipelineRunReader reader, IEngineProblems problems, CancellationToken cancellationToken,
        string? status = null)
    {
        var (run, problem) = await VisibleRunAsync(runId, access, reader, problems, cancellationToken);
        if (run is null)
        {
            return problem!;
        }

        // FR-611: the project gate route's status filter (400 VALIDATION for an unknown status).
        GateStatus? wanted = null;
        if (status is not null)
        {
            if (!EnumStrings.TryParse<GateStatus>(status, out var parsed))
            {
                return problems.FromError(PipelineRequests.Invalid("status", $"status must be one of {string.Join(", ", EnumStrings.Values<GateStatus>())}."));
            }

            wanted = parsed;
        }

        // FR-500, §8: in an app workspace running a pack the caller didn't publish, gates lose the pack's content.
        var gates = await reader.GatesAsync(run, cancellationToken, wanted);
        return TypedResults.Ok<IReadOnlyList<PipelineGateDto>>(
            await access.CanReadPackContentAsync(run.ProjectId, cancellationToken) ? gates : [.. gates.Select(PackContentRedaction.Gate)]);
    }

    private static Task<Results<Ok<PipelineGateDto>, ProblemHttpResult>> ApproveGate(
        Guid runId, Guid gateId, DecidePipelineGateRequest? request, HttpContext httpContext, PipelineRunReader reader,
        IEngineDbContext db, IGateDecisionService decisions, PipelineGateDecisions decider, IEngineProblems problems,
        CancellationToken cancellationToken) =>
        DecideAsync(runId, gateId, request, approve: true, httpContext, reader, db, decisions, decider, problems, cancellationToken);

    private static Task<Results<Ok<PipelineGateDto>, ProblemHttpResult>> RejectGate(
        Guid runId, Guid gateId, DecidePipelineGateRequest? request, HttpContext httpContext, PipelineRunReader reader,
        IEngineDbContext db, IGateDecisionService decisions, PipelineGateDecisions decider, IEngineProblems problems,
        CancellationToken cancellationToken) =>
        DecideAsync(runId, gateId, request, approve: false, httpContext, reader, db, decisions, decider, problems, cancellationToken);

    /// <summary>
    /// FR-301, FR-611: the request must be valid (400), the run exist and the caller be allowed to decide on its project
    /// (404/403, in the 1.0.0 project gate route's order), the gate belong to the run (404); then
    /// <see cref="PipelineGateDecisions"/> decides it, as for a one-click approval link: the host's gate service for a Build
    /// project's run (its rules, errors, follow-ups and audit), the engine for an engine-controlled run (FR-332).
    /// </summary>
    private static async Task<Results<Ok<PipelineGateDto>, ProblemHttpResult>> DecideAsync(
        Guid runId,
        Guid gateId,
        DecidePipelineGateRequest? request,
        bool approve,
        HttpContext httpContext,
        PipelineRunReader reader,
        IEngineDbContext db,
        IGateDecisionService decisions,
        PipelineGateDecisions decider,
        IEngineProblems problems,
        CancellationToken cancellationToken)
    {
        request ??= new DecidePipelineGateRequest();
        if (request.Comment is { Length: > DecidePipelineGateRequest.CommentMaxLength })
        {
            return problems.FromError(PipelineRequests.Invalid("comment", $"comment must be at most {DecidePipelineGateRequest.CommentMaxLength} characters."));
        }

        if (request.TargetCheckpoint is < 1)
        {
            return problems.FromError(PipelineRequests.Invalid("targetCheckpoint", "targetCheckpoint must be 1 or more."));
        }

        var run = await reader.FindRunAsync(runId, cancellationToken);
        if (run is null)
        {
            return problems.FromError(new DomainError(EngineErrorCodes.NotFound, "The pipeline run was not found."));
        }

        if (await decisions.CheckDecideAsync(run.ProjectId, cancellationToken) is { } denied)
        {
            return problems.FromError(denied.Code == EngineErrorCodes.NotFound
                ? new DomainError(EngineErrorCodes.NotFound, "The pipeline run was not found.")
                : denied);
        }

        if (!await PipelineRunGates.OfRun(db.ApprovalGates.AsNoTracking(), run).AnyAsync(g => g.Id == gateId, cancellationToken))
        {
            return problems.FromError(new DomainError(EngineErrorCodes.NotFound, "The gate was not found in this run."));
        }

        var decided = await decider.DecideAsync(
            run, gateId, approve, new PipelineGateDecision(request.Comment, request.Decision, request.TargetCheckpoint), request.Choice, cancellationToken);
        if (decided.IsFailure)
        {
            if (decided.Error!.RetryAfter is { } wait)
            {
                httpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            }

            return problems.FromError(decided.Error!);
        }

        var dtos = await reader.ToGateDtosAsync([decided.Value], cancellationToken, run);
        var access = httpContext.RequestServices.GetRequiredService<IRunAccessPolicy>();
        return TypedResults.Ok(await access.CanReadPackContentAsync(run.ProjectId, cancellationToken) ? dtos[0] : PackContentRedaction.Gate(dtos[0]));
    }
}
