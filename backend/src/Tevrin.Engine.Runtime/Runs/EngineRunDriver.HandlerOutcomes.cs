using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Outcomes;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-395, §4.86 (0.9.0): outcomes recorded by a handler. Every handler stage (main flow and follow-up) gets the run's
/// current declared scores as an <see cref="OutcomesFact"/>. A handler that doesn't fail may return
/// <see cref="StageHandlerResult.Outcomes"/>: each is recorded as a declared outcome of the run (the §4.83 and §4.86 rules,
/// superseding included) with source <c>stage:&lt;stageId&gt;</c>. An undeclared metric or a bad value fails the stage
/// (<c>VALIDATION</c>); a metric whose target or prediction is missing is skipped and noted on the stage execution
/// (<c>OUTCOME_TARGET_MISSING: …</c> in <see cref="StageExecution.OutcomeNotes"/>, never the veto findings) without
/// failing it. The outcomes are checked before the stage's output is stored. Row ids derive from the execution, the metric and the branch, so a redelivery records nothing twice.
/// </summary>
public sealed partial class EngineRunDriver
{
    /// <summary>FR-395: <paramref name="facts"/> with the run's current declared scores (metric, then branch).</summary>
    private async Task<FactBag> WithOutcomesFactAsync(PipelineRun run, FactBag facts, CancellationToken cancellationToken)
    {
        var runId = run.Id;
        var rows = await db.OutcomeScores.AsNoTracking()
            .Where(s => s.PipelineRunId == runId && s.MetricDeclared && s.SupersededAt == null)
            .Select(s => new { s.Metric, s.Branch, s.Value, s.Score })
            .ToListAsync(cancellationToken);
        return facts.With(new OutcomesFact([.. rows
            .OrderBy(r => r.Metric, StringComparer.Ordinal).ThenBy(r => r.Branch, StringComparer.Ordinal)
            .Select(r => new CurrentOutcome(r.Metric, r.Branch, r.Value, r.Score))]));
    }

    /// <summary>FR-395: the outcomes <paramref name="handled"/> observed, checked before anything of the stage is stored
    /// (so a stage failing with <c>VALIDATION</c> stores no output version); none for a failed result.</summary>
    private IReadOnlyList<ValidDeclaredOutcome> ValidHandlerOutcomes(StageDefinition stage, PipelineDefinition definition, StageHandlerResult handled)
    {
        if (handled.Outcome == StageHandlerOutcome.Failed || handled.Outcomes.Count == 0)
        {
            return [];
        }

        var valid = DeclaredOutcomeTargets.ValidateObservations(definition, stage.Id, handled.Outcomes, time.GetUtcNow());
        return valid.IsFailure
            ? throw new JobFailedException(valid.Error!.Message, transient: false, EngineErrorCodes.Validation)
            : valid.Value;
    }

    /// <summary>FR-395: records the checked <paramref name="outcomes"/> (from <see cref="ValidHandlerOutcomes"/>).</summary>
    private async Task RecordHandlerOutcomesAsync(
        PipelineRun run, StageDefinition stage, StageExecution execution, PipelineDefinition definition, IReadOnlyList<ValidDeclaredOutcome> outcomes, CancellationToken cancellationToken)
    {
        if (outcomes.Count == 0)
        {
            return;
        }

        var now = time.GetUtcNow();
        var recorder = new DeclaredOutcomeRecorder(db);
        var missing = new List<string>();
        foreach (var outcome in outcomes)
        {
            var metric = outcome.Outcome.Metric;
            var scored = await recorder.ScoreAsync(run.Id, definition, outcome.Outcome, outcome.Value, cancellationToken);
            if (scored.IsFailure)
            {
                missing.Add($"{EngineErrorCodes.OutcomeTargetMissing}: {scored.Error!.Message}");
                LogHandlerOutcomeSkipped(logger, run.Id, stage.Id, execution.Id, metric);
                continue;
            }

            var executionId = execution.Id;
            Guid IdOf(string? branch) => AgentRunRules.RunId(executionId, $"outcome:{metric}:{branch}");
            var ids = scored.Value.Select(s => IdOf(s.Branch)).ToList();
            if (await db.OutcomeScores.AsNoTracking().AnyAsync(s => ids.Contains(s.Id), cancellationToken))
            {
                // A redelivery: this execution already recorded the metric.
                continue;
            }

            try
            {
                await recorder.StoreAsync(
                    new DeclaredOutcomeRecord(run.Id, outcome, DeclaredOutcomeTargets.StageSource(stage.Id), null, now) { IdOf = IdOf },
                    scored.Value,
                    cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is DbException { SqlState: "23505" })
            {
                throw new JobFailedException(
                    $"'{metric}' was recorded for this run at the same time as stage '{stage.Id}' recorded it.", transient: true, EngineErrorCodes.Conflict);
            }

            LogHandlerOutcomeRecorded(logger, run.Id, stage.Id, metric, scored.Value.Count);
        }

        if (missing.Count > 0)
        {
            var earlier = string.IsNullOrEmpty(execution.OutcomeNotes) ? [] : JsonSerializer.Deserialize<List<string>>(execution.OutcomeNotes) ?? [];
            execution.OutcomeNotes = JsonSerializer.Serialize(earlier.Concat(missing).ToList());
        }
    }

    /// <summary>FR-394: a repeating check's failure was absorbed: whatever its handler's storing added or changed (an output
    /// version, feedback entries, outcome scores) and didn't save is dropped, so the check's own save records only the
    /// execution's outcome and the next check.</summary>
    private void DiscardUnsaved(StageExecution keep)
    {
        foreach (var entry in db.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && !ReferenceEquals(e.Entity, keep))
            .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline run {PipelineRunId} stage {StageId} recorded declared outcome {Metric} ({ScoreCount} scores)")]
    private static partial void LogHandlerOutcomeRecorded(ILogger logger, Guid pipelineRunId, string stageId, string metric, int scoreCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pipeline run {PipelineRunId} stage {StageId} (execution {StageExecutionId}) skipped declared outcome {Metric}: OUTCOME_TARGET_MISSING")]
    private static partial void LogHandlerOutcomeSkipped(ILogger logger, Guid pipelineRunId, string stageId, Guid stageExecutionId, string metric);
}
