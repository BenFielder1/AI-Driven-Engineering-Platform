using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Stack;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Agents;

/// <summary>
/// FR-636, FR-637, §4.137: the job of one step that may run beside others. The attempt itself is the same as one at a time;
/// here are its start, its stop and its turn to join the project branch.
/// </summary>
public sealed partial class SdlcExecutionStageHandler
{
    /// <summary>How long a step's job waits before it asks again whether it may go on (<see cref="StepResume.Later"/>).</summary>
    private static readonly TimeSpan ResumeRecheck = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Runs the step the job names. A step that is gone, done or no longer allowed to start ends the job quietly:
    /// <see cref="ExecutionContinuationHook"/> schedules what comes next.
    /// </summary>
    private async Task RunStepJobAsync(JobExecution job, Guid projectId, Guid stepId, CancellationToken cancellationToken)
    {
        using var run = await stepRuns.EnterAsync(projectId, stepId, cancellationToken);
        try
        {
            if (job.Attempt > 1)
            {
                // The wait for a rate limit is over: steps it held back may start too.
                await scheduler.ScheduleAsync(projectId, exceptJobId: null, continueOne: false, run.Token);
            }

            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, run.Token);
            if (project is null || await ExecutionQueries.CurrentPlanIdAsync(db, projectId, run.Token) is not { } planId)
            {
                LogSkipped(logger, "the project or its plan is gone");
                return;
            }

            var steps = await ExecutionQueries.CurrentStepsAsync(db, planId, track: true, run.Token);
            if (steps.FirstOrDefault(s => s.Id == stepId) is not { Status: StepStatus.Pending or StepStatus.Rejected or StepStatus.InProgress } step)
            {
                LogSkipped(logger, "the step is gone or done");
                return;
            }

            await RunStepAsync(job, project, planId, step, steps, step.Status == StepStatus.InProgress, run.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or DbUpdateException or JobFailedException && !cancellationToken.IsCancellationRequested)
        {
            // Deleting the project deletes this job too, so there is nothing to retry or report. A save that was under way, such as
            // the one of a paid call, fails on the missing project.
            if (!await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId, cancellationToken))
            {
                LogProjectDeleted(logger, stepId);
                return;
            }

            if (ex is not OperationCanceledException || !run.Stopped)
            {
                throw;
            }

            // Failed for good, so its agent run doesn't stay running; whoever stopped it removes the checkout.
            LogStopped(logger, stepId);
            throw new JobFailedException("The step was stopped.", transient: false, ErrorCodes.Conflict);
        }
    }

    /// <summary>
    /// <see cref="BeginAttemptAsync"/> under the project's lock, if the step may still start: whether the attempt is new, or
    /// <c>null</c> when it may not.
    /// </summary>
    private Task<bool?> BeginStepJobAsync(JobExecution job, Project project, ExecutionStep step, VersionStackContext version, CancellationToken cancellationToken) =>
        ProjectExecutionLock.RunAsync<bool?>(
            db,
            project.Id,
            async () =>
            {
                if (await scheduler.MayStartAsync(project.Id, job.Id, step.StepNumber, version.Stack, cancellationToken))
                {
                    return await BeginAttemptAsync(job, project, step, cancellationToken);
                }

                LogSkipped(logger, "the step may not start now");
                return null;
            },
            cancellationToken);

    /// <summary>
    /// Whether a step that is in progress may go on in its own job. While another job may be working on it, the job is put back to
    /// ask again: if it ended here, the step could stay in progress with no job.
    /// </summary>
    private async Task<bool> MayResumeStepJobAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var resume = await ProjectExecutionLock.RunAsync(db, projectId, () => scheduler.ResumeAsync(projectId, cancellationToken), cancellationToken);
        if (resume == StepResume.Later)
        {
            throw new JobDeferredException("Waiting for the job that may be working on this step.", time.GetUtcNow() + ResumeRecheck);
        }

        if (resume == StepResume.No)
        {
            LogSkipped(logger, "the project is not in execution");
        }

        return resume == StepResume.Now;
    }

    /// <summary>The Guardian (FR-32) on <paramref name="changes"/>, compared with the branch's commit <paramref name="baseCommit"/>.</summary>
    private async Task<GuardianResult> CheckAsync(
        StepAttempt attempt, IReadOnlyList<StepFileChange> changes, FallbackReply? fallback, string baseCommit, IReadOnlyList<StepState> states, CancellationToken cancellationToken)
    {
        var (step, project, version) = (attempt.Step, attempt.Project, attempt.Version);
        List<ProducedFile> files = [.. changes.Select(c => new ProducedFile(c.Path, c.Content ?? string.Empty, c.Kind == StepFileChangeKind.Deleted))];
        var previous = step.Origin == StepOrigin.BuildFix
            ? await Git(() => workingCopies.ReadTextAtCommitAsync(project.Id, baseCommit, [.. files.Select(f => f.Path)], MaxPreviousContentBytes, cancellationToken))
            : null;
        var result = fallback is { Unreadable: true }
            ? new GuardianResult([])
            : ExecutionGuardian.Validate(new GuardianInput(
                step.StepNumber,
                fallback?.StepNumber ?? step.StepNumber,
                states,
                [.. files, .. (fallback?.NotWritten ?? []).Select(f => f.File)],
                project.MaxFilesPerStep,
                version.ExistsOnBase,
                version.Stack)
            {
                // FR-257: a build-fix step may not hide errors, compared with each file's content before the step.
                BuildFix = previous is not null,
                PreviousContent = previous is null ? null : path => previous.GetValueOrDefault(PathRules.Normalize(path)),
            });
        return new GuardianResult(
        [
            .. result.Violations,
            .. fallback?.Violations ?? [],
            .. (fallback?.NotWritten ?? []).Select(f => f.Refusal).Where(r => !result.Errors.Any(e => e.Path == r.Path)),
            .. changes.Where(c => c.Binary).Select(c => new GuardianViolation(
                GuardianCheck.SingleStep, ErrorCodes.InvalidOutput, ViolationSeverity.Error, $"'{c.Path}' is not a text file.", c.Path)),
        ]);
    }

    /// <summary>
    /// FR-637, §4.137 Join: when it is the step's turn, the Guardian checks the change as it would be on the branch's newest
    /// commit; then it becomes one commit there and is pushed. A change that doesn't fit makes the step run again.
    /// </summary>
    private async Task JoinInTurnAsync(
        StepAttempt attempt, StepCheckout checkout, string checkpoint, FallbackReply? fallback, GuardianResult judged, Guid runId, CancellationToken cancellationToken)
    {
        var (step, project, branch) = (attempt.Step, attempt.Project, attempt.Working.Branch);
        var coAuthor = await commitCredit.ForStepAsync(project.Id, attempt.PlanId, cancellationToken);
        using var turn = await joinQueue.EnterAsync(project.Id, cancellationToken);
        while (true)
        {
            var preview = (await Git(() => checkouts.PreviewJoinAsync(project.Id, branch, checkpoint, cancellationToken)))!;
            if (preview.Changes is not { } changes)
            {
                await RunAgainAsync(attempt, judged, preview.Conflicts, runId, cancellationToken);
                return;
            }

            if (changes.Count == 0)
            {
                await CompleteUnchangedAsync(attempt, runId, cancellationToken); // another step already did the same
                return;
            }

            var result = judged;
            if (preview.Head != checkout.BaseCommit)
            {
                var states = await ExecutionQueries.CurrentStepsAsync(db, attempt.PlanId, track: false, cancellationToken);
                result = await CheckAsync(attempt, changes, fallback, preview.Head, [.. states.Select(ExecutionQueries.ToState)], cancellationToken);
                if (!result.Accepted)
                {
                    await RejectAsync(project.Id, step, result, runId, cancellationToken);
                    return;
                }
            }

            // Under the project's lock, so a rollback comes either before the commit (and the step is found changed) or after it.
            // Inside the working copy's lock, so nobody waits for the project's while a fetch or a push goes on.
            var message = CodeGeneration.CommitMessage(step.StepNumber, step.Title, changes.Select(c => c.Path), step.Id, coAuthor);
            var changed = false;
            Task<StepJoinResult> IfUnchanged(Func<Task<StepJoinResult>> join) => ProjectExecutionLock.RunAsync(
                db,
                project.Id,
                async () =>
                {
                    changed = !await IsUnchangedAsync(step, cancellationToken);
                    return changed ? new StepJoinResult(StepJoinStatus.BranchMoved, null, []) : await join();
                },
                cancellationToken);
            var joined = (await Git(() => checkouts.JoinAsync(project.Id, branch, step.Id, checkpoint, message, cancellationToken, preview.Head, IfUnchanged)))!;
            if (changed)
            {
                await stepEdits.DropAsync(project.Id, step.Id);
                throw StepChanged();
            }

            if (joined.Status == StepJoinStatus.BranchMoved)
            {
                continue;
            }

            if (joined.Commit is not { } commit)
            {
                await RunAgainAsync(attempt, result, joined.Conflicts, runId, cancellationToken);
                return;
            }

            await CompleteAsync(project.Id, attempt.PlanId, step, attempt.Steps, commit, [.. result.Warnings], attempt.Working, runId, cancellationToken);
            return;
        }
    }

    /// <summary>
    /// FR-637: the change doesn't fit the branch. The step runs again from the newest commit, after a second failure with no
    /// other step beside it, and keeps its attempt number (<see cref="StepJoinRules"/>). It fails like a rejection only when it
    /// ran alone.
    /// </summary>
    private async Task RunAgainAsync(StepAttempt attempt, GuardianResult result, IReadOnlyList<string> conflicts, Guid runId, CancellationToken cancellationToken)
    {
        var (step, projectId) = (attempt.Step, attempt.Project.Id);
        LogDoesNotFit(logger, step.StepNumber, conflicts.Count);
        var violation = DoesNotFit(conflicts);
        var outcome = StepJoinRules.AfterJoin(applied: false, step.Attempt, step.JoinFailures);
        step.JoinFailures = outcome.JoinFailures;
        (step.BaseCommit, step.CheckpointRef, step.HandOff, step.Continuations) = (null, null, null, 0);
        if (outcome.Action == StepJoinAction.Reject)
        {
            await RejectAsync(projectId, step, new GuardianResult([.. result.Violations, violation]), runId, cancellationToken);
            await stepEdits.DropAsync(projectId, step.Id);
            return;
        }

        await ProjectExecutionLock.RunAsync(
            db,
            projectId,
            async () =>
            {
                var now = time.GetUtcNow();
                var ran = step.Attempt;
                step.Status = outcome.Status;
                step.Attempt = outcome.Attempt;
                await StepAttemptRecorder.RecordAsync(db, step, StepAttemptOutcome.Error, runId, [violation], result.Warnings, [], now, cancellationToken);
                db.AddEvent(
                    EventTypes.StepRejected,
                    projectId,
                    new
                    {
                        stepId = step.Id,
                        stepNumber = step.StepNumber,
                        attempt = ran,
                        retry = true,
                        joinFailures = outcome.JoinFailures,
                        runsAlone = outcome.Action == StepJoinAction.RunAlone,
                        codes = new[] { violation.Code },
                        errorCount = 1,
                        warningCount = result.Warnings.Count(),
                    },
                    SystemActor.Name,
                    now);
                await SaveStepAsync(cancellationToken);
                return true;
            },
            cancellationToken);
        await stepEdits.DropAsync(projectId, step.Id);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepId} was stopped while it ran")]
    private static partial void LogStopped(ILogger logger, Guid stepId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepId} ended: its project was deleted")]
    private static partial void LogProjectDeleted(ILogger logger, Guid stepId);
}
