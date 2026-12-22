using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Execution;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Agents;

/// <summary>
/// §4.9: when an execution job succeeds, start what comes next in the same transaction, unless the project left execution,
/// is paused (FR-37) or has nothing runnable (all completed, or a step is blocked): the next job, or with parallel steps
/// those that may run now (FR-636, <see cref="StepScheduler"/>).
/// </summary>
public sealed class ExecutionContinuationHook(StepScheduler scheduler) : IJobSucceededHook
{
    public async Task OnJobSucceededAsync(IEngineDbContext engineDb, JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Type == SdlcJobTypes.Execution && job.ProjectId is { } projectId)
        {
            await scheduler.ScheduleAsync(projectId, job.Id, continueOne: true, cancellationToken);
        }
    }
}

/// <summary>
/// An execution job that ends without succeeding (dead-lettered by the handler or the lease reaper, or failed permanently)
/// must not leave its step <c>in_progress</c>: that would stop execution and refuse every rollback (<c>ROLLBACK_BLOCKED</c>)
/// forever. The step's attempt is over, so it becomes <c>rejected</c> with its attempt count kept
/// (<see cref="StepRules.AbandonAttempt"/>) and a <c>STEP_REJECTED</c> event (<c>interrupted: true</c>); starting execution
/// again retries it. FR-636: a job that names a step touches only that one. For a job that names none, nothing changes while
/// another such job of the project is still running, and steps that have a job of their own are left to it. A step's job that
/// was stopped because its plan was replaced schedules the new plan's steps, as the job without a step picks them up on its
/// retry; not when a rollback cancelled it.
/// </summary>
public sealed partial class ExecutionJobEndedHook(StepScheduler scheduler, TimeProvider time, ILogger<ExecutionJobEndedHook> logger) : IJobEndedHook
{
    public async Task OnJobEndedAsync(IEngineDbContext engineDb, JobEnded job, CancellationToken cancellationToken)
    {
        var db = engineDb.AsTevrin();
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(job);
        if (job.JobType != SdlcJobTypes.Execution || job.ProjectId is not { } projectId)
        {
            return;
        }

        var otherRunning = job.StepId is null && await db.Jobs.AsNoTracking().AnyAsync(
            j => j.StepId == null && j.ProjectId == projectId && j.Type == SdlcJobTypes.Execution && j.Status == JobStatus.Running && j.Id != job.JobId,
            cancellationToken);
        if (otherRunning)
        {
            return;
        }

        var steps = await db.ExecutionSteps
            .Where(s => s.ProjectId == projectId && s.Status == StepStatus.InProgress)
            .Where(s => job.StepId != null
                ? s.Id == job.StepId
                : !db.Jobs.Any(j => j.StepId == s.Id && j.Type == SdlcJobTypes.Execution && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running)))
            .ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        foreach (var step in steps)
        {
            var change = StepRules.AbandonAttempt(step.Status);
            if (!change.Changed)
            {
                continue;
            }

            step.Status = change.NewStatus;

            // D-V2-14: the interrupted attempt is recorded as an error (with its run, when the provider was called).
            var runId = await StepAttemptRecorder.AttemptRunIdAsync(db, job.JobId, step, cancellationToken);
            await StepAttemptRecorder.RecordAsync(db, step, StepAttemptOutcome.Error, runId, [], [], [], now, cancellationToken, keepExisting: true);
            db.AddEvent(
                EventTypes.StepRejected,
                projectId,
                new
                {
                    stepId = step.Id,
                    stepNumber = step.StepNumber,
                    attempt = step.Attempt,
                    retry = true,
                    interrupted = true,
                    deadLettered = job.DeadLettered,
                    codes = Array.Empty<string>(),
                    errorCount = 0,
                    warningCount = 0,
                },
                SystemActor.Name,
                now);
            LogAbandoned(logger, step.StepNumber, step.Attempt, job.JobId);
        }

        // A rollback cancels the job in its own unit of work before it runs the hooks: it never starts steps, so neither does this.
        var cancelled = db.ChangeTracker.Entries<Job>().Any(e => e.Entity.Id == job.JobId && e.Entity.Status == JobStatus.Cancelled);
        if (!cancelled && job.StepId is { } own && !await db.ExecutionSteps.AsNoTracking().AnyAsync(s => s.Id == own && s.Status != StepStatus.Invalidated, cancellationToken))
        {
            await scheduler.ScheduleAsync(projectId, job.JobId, continueOne: true, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Step {StepNumber} attempt {Attempt} was abandoned because execution job {JobId} ended; the step is rejected and will be retried")]
    private static partial void LogAbandoned(ILogger logger, int stepNumber, int attempt, Guid jobId);
}

public static class ExecutionJobServiceCollectionExtensions
{
    /// <summary>The execution runner (FR-31–FR-37): job handler, continuation and the endpoints' services (the completion hook is registered by <c>AddPullRequests</c>).</summary>
    public static IServiceCollection AddExecution(this IServiceCollection services)
    {
        services.AddScoped<WorkingCopyPreparer>();
        services.AddScoped<StepPackLoader>();
        services.AddScoped<StepEditsCleaner>();
        services.AddScoped<StepScheduler>();
        services.AddSingleton<StepRunRegistry>();
        services.AddSingleton<StepJoinTurns>();
        services.AddScoped<ExecutionService>();
        services.AddScoped<ExecutionRunReader>();
        services.AddScoped<IJobSucceededHook, ExecutionContinuationHook>();
        services.AddScoped<IJobEndedHook, ExecutionJobEndedHook>();
        return services;
    }
}
