using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Stages;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>
/// FR-354, §4.70: follow-up stages. When a run completes, one delayed <c>stage.run</c> job per declared duration is queued
/// in the completing save (<c>run_after = completed_at + after</c>). Each runs its stage's agent on the completed run: it
/// reads the run's artifacts and outcome scores, stores its output with variant <c>followup:&lt;duration&gt;</c> (never the
/// main flow's latest-locked version), and records a stage execution with that <c>followup</c> label. The run stays
/// <c>completed</c>; a failure retries the job like any other and never changes the run.
/// FR-394 (0.9.0): a follow-up stage may be a handler stage, whose output is stored labelled the same way; a repeating
/// entry runs checks <c>followup:&lt;every&gt;#&lt;n&gt;</c>, each queueing the next as §4.88 says
/// (<see cref="FollowUpRules.AfterCheck"/>). FR-397: a follow-up's <c>writes_feedback</c> reads its labelled output.
/// </summary>
public sealed partial class EngineRunDriver
{
    /// <summary>Queues the run's follow-ups (in the caller's save), due from <paramref name="completedAt"/>.</summary>
    private void ScheduleFollowUps(PipelineRun run, PipelineDefinition definition, DateTimeOffset completedAt)
    {
        // D-0.9.0-30: a run that ended vetoed schedules no follow-ups.
        foreach (var followUp in FollowUpRules.Schedule(definition, completedAt, run.Outcome))
        {
            jobs.Enqueue(
                EngineJobTypes.StageRun,
                new StageRunPayload(run.Id, Guid.CreateVersion7()) { FollowUpStage = followUp.Stage, FollowUp = followUp.Label },
                run.ProjectId,
                completedAt,
                followUp.DueAt);
            LogFollowUpScheduled(logger, run.Id, followUp.Stage, followUp.Label, followUp.DueAt);
        }
    }

    private async Task DriveFollowUpAsync(JobExecution job, PipelineRun run, StageRunPayload payload, CancellationToken cancellationToken)
    {
        var execution = await db.StageExecutions.FirstOrDefaultAsync(e => e.Id == payload.StageExecutionId, cancellationToken);
        if (FollowUpRules.IsStale(run, execution))
        {
            LogStale(logger, run.Id, payload.StageExecutionId, "the run is not completed or the follow-up already ran");
            return;
        }

        var resolved = await definitions.ResolveAsync(run, cancellationToken);
        if (resolved is not { Available: true })
        {
            throw new JobFailedException(
                $"Pipeline run {run.Id} is pinned to a definition this build can't run.", transient: false, EngineErrorCodes.DefinitionUnavailable);
        }

        var definition = resolved.Definition;
        if (!FollowUpRules.IsDeclared(definition, payload.FollowUpStage, payload.FollowUp) || definition.FindStage(payload.FollowUpStage) is not { } stage)
        {
            throw new JobFailedException(
                $"Follow-up '{payload.FollowUp}' of stage '{payload.FollowUpStage}' is not in the run's definition.", transient: false, EngineErrorCodes.Validation);
        }

        // FR-394: an external handler needs an external_action gate, which a completed run can't decide; it is refused
        // before any execution is opened.
        if (stage.Handler is { } external && handlers.IsExternal(external))
        {
            throw new JobFailedException(
                $"Follow-up stage '{stage.Id}' names the external handler '{external}', whose external_action gate can't be decided on a completed run.",
                transient: false,
                EngineErrorCodes.DefinitionUnavailable);
        }

        if (execution is null)
        {
            execution = await StageExecutionWriter.EnterFollowUpAsync(
                db, payload.StageExecutionId, run.Id, stage.Id, payload.FollowUp!, run.Checkpoint, time.GetUtcNow(), cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (stage.Handler is { } handler)
        {
            await DriveHandlerFollowUpAsync(job, run, stage, execution, definition, handler, payload.FollowUp!, cancellationToken);
            return;
        }

        var result = await agents.RunAsync(
            new AgentStageRequest(run.Id, stage.Id, JobTriggers.StageEntered)
            {
                AgentRunId = AgentRunRules.RunId(job.Id, AgentRunKey),
                JobAttempt = job.Attempt,
                JobId = job.Id,
                Variant = payload.FollowUp,
            },
            cancellationToken);
        result.ThrowIfFailed();
        if (result.End != AgentStageEnd.Stored)
        {
            throw new JobFailedException(
                $"Follow-up '{payload.FollowUp}' of stage '{stage.Id}' stored no output.", transient: false, EngineErrorCodes.Validation);
        }

        // FR-397: writes_feedback on an agent follow-up stage reads its labelled output.
        await WriteFeedbackAsync(run, stage, execution, definition, OutputText(result.Last), cancellationToken, payload.FollowUp);
        execution.ExitedAt = time.GetUtcNow();
        execution.Outcome = GenericRunStatus.Completed.ToWire();
        await db.SaveChangesAsync(cancellationToken);
        LogFollowUpDone(logger, run.Id, stage.Id, payload.FollowUp!);
    }

    /// <summary>
    /// FR-394: a handler follow-up. Its output (when it returns one and the stage declares an output) is stored labelled
    /// <paramref name="label"/>, and <c>writes_feedback</c> applies. A one-off follow-up fails like any job; one that answers
    /// <c>Waiting</c> has no later check, so it records <c>followup_expired</c>. A check of a repeating follow-up records its
    /// outcome and queues the next (§4.88) in one save; a failed check (the handler's <c>Failed</c>, or a permanent error)
    /// is recorded, keeps the next check due, and then fails its own job with the handler's error.
    /// </summary>
    private async Task DriveHandlerFollowUpAsync(
        JobExecution job,
        PipelineRun run,
        StageDefinition stage,
        StageExecution execution,
        PipelineDefinition definition,
        string handler,
        string label,
        CancellationToken cancellationToken)
    {
        var check = FollowUpRules.ReadCheckLabel(label);
        var repeat = check is not null && FollowUpRules.EntryOf(definition, stage.Id) is { } entry ? FollowUpRules.Repeat(entry) : null;
        var completedAt = run.CompletedAt ?? execution.EnteredAt;
        var request = new StageHandlerRequest(run.Id, run.ProjectId, run.DefinitionHash, handler, stage.Id)
        {
            PackVersionId = run.PackVersionId, // FR-464, FR-624: the version's definition and rules
            // FR-395: the run's current declared scores, so a repeating check can skip metrics it has recorded.
            Facts = await WithOutcomesFactAsync(
                run,
                (await JobFactsAsync(job, run, definition, stage, stage.Handler, stage.HandlerInputs, cancellationToken)).With(new FollowUpFact(label, check?.Check ?? 1, completedAt)),
                cancellationToken),
        };

        StageHandlerResult handled;
        var absorbed = false;
        try
        {
            handled = (await handlers.RunAsync(request, cancellationToken)).RequireRan(handler);
            if (repeat is null)
            {
                handled.ThrowIfFailed(handler);
            }

            // FR-395: the outcomes are checked before anything is stored.
            var observed = ValidHandlerOutcomes(stage, definition, handled);
            if (handled.Outcome != StageHandlerOutcome.Failed && handled.Output is { } produced && definition.FindArtifact(stage.Output) is { } produces)
            {
                await StoreHandlerOutputAsync(run, stage, execution, produces, produced, cancellationToken, label);
                await WriteFeedbackAsync(run, stage, execution, definition, produced, cancellationToken, label);
            }

            // FR-395: a check that doesn't fail (Waiting too: a repeating handler records each outcome as it is reached).
            await RecordHandlerOutcomesAsync(run, stage, execution, definition, observed, cancellationToken);
        }
        catch (Exception ex) when (repeat is not null && FollowUpCheckFailures.AsFailedCheck(ex, cancellationToken) is { } failedCheck)
        {
            // §4.88: a failed check (any error, transient or not) fails that check only; the next one stays due.
            LogFollowUpCheckFailed(logger, ex, run.Id, stage.Id, label);
            handled = failedCheck;
            absorbed = true;

            // What the failed storing added or changed and didn't save mustn't ride along with the check's own save.
            DiscardUnsaved(execution);
        }

        var now = time.GetUtcNow();
        FollowUpCheckStep step;
        Job? queued = null;
        var (jobId, cancelled) = (job.Id, JobStatus.Cancelled);
        if (repeat is null || check is not { } c)
        {
            step = FollowUpRules.AfterOneOff(handled.Outcome);
        }
        else
        {
            var failures = FollowUpRules.ConsecutiveFailures(await EarlierChecksAsync(run, stage.Id, c.Every, c.Check, cancellationToken));
            step = FollowUpRules.AfterCheck(repeat, c.Check, handled.Outcome, failures, completedAt, now);

            // §4.88: cancelling the completed run while this check ran cancelled its job; it queues no next check.
            if (step.NextCheck is not null && await db.Jobs.AsNoTracking().AnyAsync(j => j.Id == jobId && j.Status == cancelled, cancellationToken))
            {
                step = FollowUpRules.WhenCancelled(step);
            }

            if (step is { NextCheck: { } next, NextDueAt: { } dueAt })
            {
                var nextLabel = FollowUpRules.CheckLabel(c.Every, next);
                queued = jobs.Enqueue(
                    EngineJobTypes.StageRun,
                    new StageRunPayload(run.Id, Guid.CreateVersion7()) { FollowUpStage = stage.Id, FollowUp = nextLabel },
                    run.ProjectId,
                    now,
                    dueAt);
                LogFollowUpScheduled(logger, run.Id, stage.Id, nextLabel, dueAt);
            }
        }

        execution.ExitedAt = now;
        execution.Outcome = step.Outcome;
        await db.SaveChangesAsync(cancellationToken);

        // A cancel that committed between the check above and this save: the check cancels the job it just queued.
        if (queued is not null && await db.Jobs.AsNoTracking().AnyAsync(j => j.Id == jobId && j.Status == cancelled, cancellationToken))
        {
            queued.Status = JobStatus.Cancelled;
            queued.CompletedAt = now;
            execution.Outcome = FollowUpRules.CancelledOutcome;
            await db.SaveChangesAsync(cancellationToken);
        }

        LogFollowUpCheck(logger, run.Id, stage.Id, label, execution.Outcome);
        if (handled.Outcome == StageHandlerOutcome.Failed)
        {
            throw new JobFailedException(
                handled.Message ?? $"Stage handler '{handler}' failed.",
                transient: false,
                handled.ErrorCode ?? (absorbed ? null : EngineErrorCodes.Validation));
        }
    }

    /// <summary>FR-394: the finished earlier checks of the repeat every <paramref name="every"/> of <paramref name="stageId"/>
    /// (check number and outcome).</summary>
    private async Task<IReadOnlyList<(int Check, string? Outcome)>> EarlierChecksAsync(
        PipelineRun run, string stageId, string every, int check, CancellationToken cancellationToken)
    {
        var (runId, prefix) = (run.Id, FollowUpRules.LabelPrefix + every + "#");
        var rows = await db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == stageId && e.FollowUp != null && e.FollowUp.StartsWith(prefix) && e.ExitedAt != null)
            .Select(e => new { e.FollowUp, e.Outcome })
            .ToListAsync(cancellationToken);
        var earlier = new List<(int Check, string? Outcome)>();
        foreach (var row in rows)
        {
            if (FollowUpRules.ReadCheckLabel(row.FollowUp) is { } read && string.Equals(read.Every, every, StringComparison.Ordinal) && read.Check < check)
            {
                earlier.Add((read.Check, row.Outcome));
            }
        }

        return earlier;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Pipeline run {PipelineRunId} follow-up {StageId} ({FollowUp}) failed this check")]
    private static partial void LogFollowUpCheckFailed(ILogger logger, Exception exception, Guid pipelineRunId, string stageId, string followUp);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline run {PipelineRunId} follow-up {StageId} ({FollowUp}) ended {FollowUpOutcome}")]
    private static partial void LogFollowUpCheck(ILogger logger, Guid pipelineRunId, string stageId, string followUp, string followUpOutcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline run {PipelineRunId} follow-up {StageId} ({FollowUp}) scheduled for {DueAt}")]
    private static partial void LogFollowUpScheduled(ILogger logger, Guid pipelineRunId, string stageId, string followUp, DateTimeOffset dueAt);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pipeline run {PipelineRunId} follow-up {StageId} ({FollowUp}) stored its output")]
    private static partial void LogFollowUpDone(ILogger logger, Guid pipelineRunId, string stageId, string followUp);
}
