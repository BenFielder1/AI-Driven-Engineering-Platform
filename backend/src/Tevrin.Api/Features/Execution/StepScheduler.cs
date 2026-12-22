using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Stack;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Execution;

/// <summary>A project's current plan as the scheduler sees it (FR-636).</summary>
public sealed record StepScheduleState(Guid PlanId, IReadOnlyList<ExecutionStep> Steps, StepDispatchFacts Facts, long? TokenBudget, long TokensUsed)
{
    public bool BudgetUsedUp => Engine.Domain.Agents.TokenBudget.IsExhausted(TokenBudget, TokensUsed);
}

/// <summary>Whether a step's own job may go on with a step that is already in progress (<see cref="StepScheduler.ResumeAsync"/>).</summary>
public enum StepResume
{
    /// <summary>The project isn't in execution any more.</summary>
    No = 0,

    /// <summary>Another job may be working on the step: ask again later.</summary>
    Later = 1,

    Now = 2,
}

/// <summary>
/// FR-636, §4.137: starts the steps that may run now. <see cref="StepDispatchRules"/> and <see cref="ParallelSteps"/> decide;
/// this reads their facts and queues the jobs under <see cref="ProjectExecutionLock"/>, so two steps that finish at once
/// can't both start the same step or start too many. It runs in the execution job that names no step, and again whenever an
/// execution job ends.
/// </summary>
public sealed partial class StepScheduler(TevrinDbContext db, JobEnqueuer jobs, VersionStackLoader stacks, IWorkspaceDisk disk, TimeProvider time, ILogger<StepScheduler> logger)
{
    /// <summary>
    /// Queues what starts now: a job per step, or with <paramref name="continueOne"/> the next job that runs one step at a time
    /// (as in 1.0.0). <paramref name="exceptJobId"/> is the job that is asking. Uses the caller's transaction and leaves the
    /// save to it, or else a transaction of its own.
    /// </summary>
    public async Task<StepDispatchMode> ScheduleAsync(Guid projectId, Guid? exceptJobId, bool continueOne, CancellationToken cancellationToken)
    {
        var stack = await StackAsync(projectId, cancellationToken);
        if (db.Database.CurrentTransaction is not null)
        {
            await ProjectExecutionLock.TakeAsync(db, projectId, cancellationToken);
            return await ScheduleCoreAsync(projectId, exceptJobId, continueOne, stack, cancellationToken);
        }

        return await ProjectExecutionLock.RunAsync(
            db,
            projectId,
            async () =>
            {
                var mode = await ScheduleCoreAsync(projectId, exceptJobId, continueOne, stack, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                return mode;
            },
            cancellationToken);
    }

    private async Task<StepDispatchMode> ScheduleCoreAsync(Guid projectId, Guid? exceptJobId, bool continueOne, StackResolution? stack, CancellationToken cancellationToken)
    {
        if (await ReadAsync(projectId, exceptJobId, stack, cancellationToken) is not { } state)
        {
            return StepDispatchMode.Wait;
        }

        var decision = StepDispatchRules.Decide(state.Facts);
        var now = time.GetUtcNow();
        if (decision.Mode == StepDispatchMode.OneAtATime)
        {
            if (continueOne && !state.Facts.OnHold && ExecutionRules.ShouldContinue(state.Facts.Steps, state.Facts.Paused))
            {
                await jobs.EnqueueAsync(SdlcJobTypes.Execution, new ExecutionJobPayload(projectId, ExecutionJobPayload.Continue), projectId, cancellationToken);
            }

            return decision.Mode;
        }

        if (decision.Starts.Count == 0)
        {
            return decision.Mode;
        }

        if (state.BudgetUsedUp)
        {
            await RefuseAsync(projectId, state, decision.Starts[0], now, cancellationToken);
            return decision.Mode;
        }

        foreach (var number in decision.Starts)
        {
            var step = state.Steps.Single(s => s.StepNumber == number);
            await jobs.EnqueueAsync(SdlcJobTypes.Execution, new ExecutionJobPayload(projectId, ExecutionJobPayload.Step), projectId, cancellationToken, now, stepId: step.Id);
        }

        LogStarted(logger, projectId, decision.Starts);
        return decision.Mode;
    }

    /// <summary>FR-26: says once per start of execution that the budget keeps steps from starting.</summary>
    private async Task RefuseAsync(Guid projectId, StepScheduleState state, int stepNumber, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = await LastDispatcherAsync(projectId, cancellationToken) ?? DateTimeOffset.MinValue;
        if (await db.Events.AsNoTracking().AnyAsync(e => e.ProjectId == projectId && e.Type == EventTypes.BudgetExceeded && e.CreatedAt >= since, cancellationToken))
        {
            return;
        }

        db.AddEvent(
            EventTypes.BudgetExceeded,
            projectId,
            new { agent = SdlcAgents.CodeGenerator, tokenBudget = state.TokenBudget, tokensUsed = state.TokensUsed, stepNumber },
            SystemActor.Name,
            now);
    }

    /// <summary>
    /// Whether the step's own job may start it now, read under the lock the caller holds. It asks again because the project may
    /// have been paused, or another step blocked, since the job was queued.
    /// </summary>
    public async Task<bool> MayStartAsync(Guid projectId, Guid jobId, int stepNumber, StackResolution? stack, CancellationToken cancellationToken) =>
        await ReadAsync(projectId, jobId, stack, cancellationToken) is { BudgetUsedUp: false } state
        && StepDispatchRules.MayStart(state.Facts, stepNumber);

    /// <summary>
    /// Whether the step's own job may go on with a step that is in progress, read under the lock the caller holds. While a job
    /// that names no step runs, it has to wait: that one may be on this very step (after a dead letter was retried, say), or only
    /// be starting others, which the database doesn't tell apart.
    /// </summary>
    public async Task<StepResume> ResumeAsync(Guid projectId, CancellationToken cancellationToken)
    {
        if ((await db.ReadStateAsync(projectId, cancellationToken))?.Phase != Phase.Execution)
        {
            return StepResume.No;
        }

        return await db.Jobs.AsNoTracking().AnyAsync(
            j => j.ProjectId == projectId && j.Type == SdlcJobTypes.Execution && j.StepId == null && j.Status == JobStatus.Running, cancellationToken)
            ? StepResume.Later
            : StepResume.Now;
    }

    /// <summary>Whether a step's job failed for good and nobody has started execution since.</summary>
    public async Task<bool> IsOnHoldAsync(Guid projectId, CancellationToken cancellationToken) =>
        await ReadAsync(projectId, exceptJobId: null, stack: null, cancellationToken) is { Facts.OnHold: true };

    /// <summary>FR-638: why the steps of <paramref name="planId"/> wait, by step id. Empty unless it is the plan being executed.</summary>
    public async Task<IReadOnlyDictionary<Guid, StepWait>> WaitsAsync(Guid projectId, Guid planId, CancellationToken cancellationToken)
    {
        if (await ReadAsync(projectId, exceptJobId: null, stack: null, cancellationToken, loadStack: true) is not { } state || state.PlanId != planId)
        {
            return new Dictionary<Guid, StepWait>();
        }

        var limits = state.Facts.Limits with { HeldBy = state.Facts.HeldBy ?? [] };
        var byNumber = ParallelSteps.Progress(StepDispatchRules.WithJobs(state.Facts), limits).Steps.ToDictionary(s => s.Number, s => s.Wait);
        return state.Steps.Where(s => byNumber[s.StepNumber] is not null).ToDictionary(s => s.Id, s => byNumber[s.StepNumber]!);
    }

    /// <summary>The stack's shared resources only matter when steps may run beside each other.</summary>
    private async Task<StackResolution?> StackAsync(Guid projectId, CancellationToken cancellationToken) =>
        await db.Projects.AsNoTracking().AnyAsync(p => p.Id == projectId && p.MaxParallelSteps > ParallelSteps.MinSetting, cancellationToken)
            ? (await stacks.CurrentAsync(projectId, cancellationToken, readBase: false)).Stack
            : null;

    /// <summary>The current plan's state, or <c>null</c> when the project isn't in execution. A caller that holds the project's lock loads
    /// <paramref name="stack"/> before it takes the lock; with <paramref name="loadStack"/> it is read here, only if it matters.</summary>
    private async Task<StepScheduleState?> ReadAsync(
        Guid projectId, Guid? exceptJobId, StackResolution? stack, CancellationToken cancellationToken, bool loadStack = false)
    {
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.ExecutionPaused, p.MaxParallelSteps, p.TokenBudget, p.TokensUsed })
            .FirstOrDefaultAsync(cancellationToken);
        if (project is null || (await db.ReadStateAsync(projectId, cancellationToken))?.Phase != Phase.Execution
            || await ExecutionQueries.CurrentPlanIdAsync(db, projectId, cancellationToken) is not { } planId)
        {
            return null;
        }

        if (loadStack && project.MaxParallelSteps > ParallelSteps.MinSetting)
        {
            stack = (await stacks.CurrentAsync(projectId, cancellationToken, readBase: false)).Stack;
        }

        var steps = await ExecutionQueries.CurrentStepsAsync(db, planId, track: false, cancellationToken);
        var active = await db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type == SdlcJobTypes.Execution && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running) && j.Id != exceptJobId)
            .Select(j => new { j.Id, j.StepId, j.Status, j.RunAfter, j.LastError })
            .ToListAsync(cancellationToken);

        // Jobs that ended in this unit of work but aren't saved yet: the reaper ends several in one transaction, and the hook of
        // the last one has to see that the others are over.
        var ended = db.ChangeTracker.Entries<Job>().Where(e => e.Entity.Status is not (JobStatus.Queued or JobStatus.Running)).Select(e => e.Entity.Id).ToHashSet();
        active.RemoveAll(j => ended.Contains(j.Id));
        var now = time.GetUtcNow();
        var rateLimited = active.Any(j => j.Status == JobStatus.Queued && j.RunAfter > now
            && j.LastError?.StartsWith(ErrorCodes.RateLimited, StringComparison.Ordinal) == true);
        var withJob = active.Select(j => j.StepId).OfType<Guid>().ToHashSet();
        var facts = new StepDispatchFacts(
            [.. steps.Select(s => ExecutionQueries.ToState(s, stack))],
            [.. steps.Where(s => withJob.Contains(s.Id)).Select(s => s.StepNumber)],
            DispatcherActive: active.Any(j => j.StepId is null),
            project.ExecutionPaused,
            new StepStartLimits(project.MaxParallelSteps, rateLimited, project.MaxParallelSteps > ParallelSteps.MinSetting && ParallelSteps.IsLowDiskSpace(disk.FreeBytes())),
            await HeldByAsync(projectId, [.. steps.Where(s => s.Status is StepStatus.Pending or StepStatus.Rejected && !withJob.Contains(s.Id))], cancellationToken),
            ReplacedPlanActive: withJob.Any(id => steps.All(s => s.Id != id)));
        return new StepScheduleState(planId, steps, facts, project.TokenBudget, project.TokensUsed);
    }

    /// <summary>
    /// The steps that still have to run and whose newest job ended without succeeding after execution was last started. As with
    /// one step at a time, execution then stops until somebody starts it or retries the dead letter.
    /// </summary>
    private async Task<IReadOnlyList<int>> HeldByAsync(Guid projectId, List<ExecutionStep> openSteps, CancellationToken cancellationToken)
    {
        if (openSteps.Count == 0)
        {
            return [];
        }

        var ids = openSteps.Select(s => s.Id).ToList();
        var ended = await db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type == SdlcJobTypes.Execution && j.StepId != null && ids.Contains(j.StepId.Value))
            .Select(j => new { j.StepId, j.Status, j.CreatedAt, j.CompletedAt })
            .ToListAsync(cancellationToken);
        var failed = ended.GroupBy(j => j.StepId)
            .Select(g => g.MaxBy(j => j.CreatedAt)!)
            .Where(j => j.Status is JobStatus.Dead or JobStatus.Failed)
            .ToList();
        if (failed.Count == 0)
        {
            return [];
        }

        var started = await LastDispatcherAsync(projectId, cancellationToken) ?? DateTimeOffset.MinValue;
        var holding = failed.Where(j => j.CompletedAt >= started).Select(j => j.StepId).ToHashSet();
        return [.. openSteps.Where(s => holding.Contains(s.Id)).Select(s => s.StepNumber).Order()];
    }

    /// <summary>When the newest execution job that names no step was queued: the last time execution was started.</summary>
    private Task<DateTimeOffset?> LastDispatcherAsync(Guid projectId, CancellationToken cancellationToken) =>
        db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type == SdlcJobTypes.Execution && j.StepId == null)
            .MaxAsync(j => (DateTimeOffset?)j.CreatedAt, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Project {ProjectId}: started steps {StepNumbers}")]
    private static partial void LogStarted(ILogger logger, Guid projectId, IReadOnlyList<int> stepNumbers);
}
