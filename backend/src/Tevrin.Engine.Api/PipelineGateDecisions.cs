using Microsoft.Extensions.Logging;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-301, FR-332, FR-611 (1.1.0): the one place a gate of a run is decided, for every way in: the run's gate routes
/// (the run page and the gate inbox) and a one-click approval link. The caller has checked that the user may decide and
/// that the gate belongs to <c>run</c>. The run's pinned definition must be runnable (409 <c>DEFINITION_UNAVAILABLE</c>);
/// then a host-controlled run's gate (a Build project's) is decided by the host's gate service, with its rules, errors,
/// follow-ups and audit (<see cref="IGateDecisionService"/>), and an engine-controlled run's by the engine
/// (<see cref="EngineRunControl"/>: approval re-queues the run driver, rejection follows the stage's <c>on_reject</c> or
/// fails the run). So the outcome of a decision doesn't depend on where it was made.
/// </summary>
public sealed partial class PipelineGateDecisions(
    PipelineRunReader reader,
    IGateDecisionService decisions,
    EngineRunControl control,
    IRunControlAccess runAccess,
    ILogger<PipelineGateDecisions> logger)
{
    /// <summary>Approves (<paramref name="approve"/>) or rejects gate <paramref name="gateId"/> of <paramref name="run"/>.</summary>
    public async Task<Result<ApprovalGate>> DecideAsync(
        PipelineRun run, Guid gateId, bool approve, PipelineGateDecision decision, string? choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(decision);
        var definition = await reader.DefinitionAsync(run, cancellationToken);
        if (definition is not { Available: true })
        {
            LogDefinitionUnavailable(logger, run.Id, run.DefinitionHash, gateId);
            return Result.Failure<ApprovalGate>(new DomainError(
                EngineErrorCodes.DefinitionUnavailable,
                "This run uses a pipeline definition this version of Tevrin can't run."));
        }

        if (control.IsHostControlled(run))
        {
            return approve
                ? await decisions.ApproveAsync(run.ProjectId, gateId, decision, cancellationToken)
                : await decisions.RejectAsync(run.ProjectId, gateId, decision, cancellationToken);
        }

        var tracked = await control.FindAsync(run.Id, cancellationToken);
        if (tracked is null)
        {
            return Result.Failure<ApprovalGate>(new DomainError(EngineErrorCodes.NotFound, "The pipeline run was not found."));
        }

        var engineDecision = new EngineGateDecision(runAccess.UserId, decision.Comment) { Choice = approve ? choice : null };
        return approve
            ? await control.ApproveGateAsync(tracked, gateId, engineDecision, cancellationToken)
            : await control.RejectGateAsync(tracked, gateId, engineDecision, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "DEFINITION_UNAVAILABLE: run {RunId} is pinned to definition {DefinitionHash}, which this build can't run (gate {GateId})")]
    private static partial void LogDefinitionUnavailable(ILogger logger, Guid runId, string definitionHash, Guid gateId);
}
