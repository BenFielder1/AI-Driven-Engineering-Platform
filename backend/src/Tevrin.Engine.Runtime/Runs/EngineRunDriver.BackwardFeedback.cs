using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-393, §4.87 (0.9.0): the reason a <c>route</c> or a veto's <c>on_veto: { to }</c> moved the run back reaches the agent
/// of the stage it re-entered, as D-0.9.0-9 gives a gate rejection's comment (<see cref="GateRejectionFeedbackAsync"/>). A
/// backward move closes the stage it leaves (outcome <c>route</c>) and opens the target's execution in one save at the same
/// instant, so the move that entered an execution is the top-level execution closed with outcome <c>route</c> exactly when
/// it was entered. Its stored veto findings make it a veto; otherwise the reason is the <c>route_reason</c> of that
/// execution's output (its stored artifact, else its agent run's output). Redeliveries and later attempts of the same entry
/// get the same feedback; the next entry (a forward move) gets none.
/// </summary>
public sealed partial class EngineRunDriver
{
    private async Task<string?> BackwardMoveFeedbackAsync(
        PipelineRun run, StageDefinition stage, StageExecution execution, PipelineDefinition definition, CancellationToken cancellationToken)
    {
        if (execution.Branch is not null || execution.ParentExecutionId is not null)
        {
            return null;
        }

        var (runId, enteredAt, id) = (run.Id, execution.EnteredAt, execution.Id);
        var left = await db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.Id != id && e.ExitedAt == enteredAt && e.Outcome == PipelineTransitionKinds.Route
                && e.Branch == null && e.ParentExecutionId == null && e.FollowUp == null)
            .OrderByDescending(e => e.EnteredAt).ThenByDescending(e => e.Iteration)
            .FirstOrDefaultAsync(cancellationToken);
        if (left is null || definition.FindStage(left.StageId) is not { } from)
        {
            return null;
        }

        switch (BackwardMoveFeedback.CauseOf(from, stage.Id, vetoed: left.VetoFindings is not null))
        {
            case BackwardCause.Veto:
                return BackwardMoveFeedback.OfVeto(from.Id, BackwardMoveFeedback.StoredFindings(left.VetoFindings));

            case BackwardCause.Route:
                return BackwardMoveFeedback.OfRoute(from.Id, BackwardMoveFeedback.ReadRouteReason(await RoutingOutputAsync(run, from, left, cancellationToken)));

            default:
                return null;
        }
    }

    /// <summary>The output the routing execution <paramref name="left"/> produced: its stored artifact (the newest version
    /// created while it was open), else its primary agent's last succeeded run output.</summary>
    private async Task<string?> RoutingOutputAsync(PipelineRun run, StageDefinition from, StageExecution left, CancellationToken cancellationToken)
    {
        var (runId, opened, closed) = (run.Id, left.EnteredAt, left.ExitedAt!.Value);
        if (from.Output is { } key)
        {
            var content = await db.Artifacts.AsNoTracking()
                .Where(a => a.PipelineRunId == runId && a.Type == key && a.Variant == null && a.ItemIndex == null
                    && a.CreatedAt >= opened && a.CreatedAt <= closed)
                .OrderByDescending(a => a.Version)
                .Select(a => a.Content)
                .FirstOrDefaultAsync(cancellationToken);
            if (content is not null)
            {
                return content;
            }
        }

        if (from.Agent?.Key is not { } agent)
        {
            return null;
        }

        var (stageId, succeeded) = (from.Id, AgentRunStatus.Succeeded);
        var output = await db.AgentRuns.AsNoTracking()
            .Where(r => r.PipelineRunId == runId && r.Stage == stageId && r.Agent == agent && r.Status == succeeded
                && r.CreatedAt >= opened && r.CreatedAt <= closed)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => r.Output)
            .FirstOrDefaultAsync(cancellationToken);
        return AgentOutputText(output);
    }
}
