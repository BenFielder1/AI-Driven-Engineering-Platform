using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// D-0.9.0-9 (0.9.0): the reject comment of an engine-run entry gate reaches the agent stage its <c>on_reject</c>
/// re-enters. A rejection decides the gate and enters the target in one save at the same instant, so the target's
/// execution was entered by a rejection when one of the gates re-entering it (<see cref="GateRejectionFeedback"/>) was
/// rejected exactly when the execution was entered. Mid-stage gates (tool approval, external action) never count: their
/// waiting job applies the rejection later. Redeliveries and later attempts of the same entry get the same feedback.
/// </summary>
public sealed partial class EngineRunDriver
{
    private async Task<string?> GateRejectionFeedbackAsync(
        PipelineRun run, StageDefinition stage, StageExecution execution, PipelineDefinition definition, CancellationToken cancellationToken)
    {
        if (execution.Branch is not null || execution.ParentExecutionId is not null)
        {
            return null;
        }

        var types = GateRejectionFeedback.GatesReentering(definition, stage.Id).Where(t => !EngineGates.IsMidStage(t)).ToList();
        if (types.Count == 0)
        {
            return null;
        }

        var (runId, enteredAt) = (run.Id, execution.EnteredAt);
        var gate = await db.ApprovalGates.AsNoTracking()
            .Where(g => g.PipelineRunId == runId && g.Status == GateStatus.Rejected && types.Contains(g.Type) && g.DecidedAt == enteredAt)
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new { g.Type, g.Comment })
            .FirstOrDefaultAsync(cancellationToken);
        return gate is null ? null : GateRejectionFeedback.Of(gate.Type, gate.Comment);
    }
}
