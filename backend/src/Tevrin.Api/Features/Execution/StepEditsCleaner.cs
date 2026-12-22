using Microsoft.Extensions.Options;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Infrastructure.Git;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// FR-632, FR-633: drops the saved edits of steps that start again or never run again (an escalation answered
/// <c>continue</c>, a rollback, a cascade, a dropped build fix). The step's columns change in the caller's unit of work; its
/// checkout and checkpoint are removed by <see cref="DropForgottenAsync"/> once that is committed. Removing them is
/// best effort: a step without a <c>checkpoint_ref</c> starts clean anyway. Deleting a project removes all of them with
/// its workspace.
/// §4.137: a step whose own job is working on it is stopped first, so its worktree isn't in use when it is removed.
/// </summary>
public sealed partial class StepEditsCleaner(IStepCheckouts checkouts, StepRunRegistry runs, ILogger<StepEditsCleaner> logger)
{
    private readonly HashSet<(Guid ProjectId, Guid StepId)> _forgotten = [];
    private readonly HashSet<(Guid ProjectId, Guid StepId)> _stopped = [];

    /// <summary>Clears what <paramref name="step"/> remembers of its attempts' edits (the caller saves).</summary>
    public void Forget(ExecutionStep step)
    {
        ArgumentNullException.ThrowIfNull(step);

        // A step in progress may still work in its checkout. If its own job runs it, that is stopped after the commit; the job
        // that runs one step at a time finds the step changed and drops the checkout itself; and one whose job only waits for a
        // retry leaves it to us. A completed step dropped its checkout when it joined.
        if (step.Status == StepStatus.InProgress)
        {
            Stop(step.ProjectId, step.Id);
        }

        if (step.Status is not (StepStatus.InProgress or StepStatus.Completed) && step.BaseCommit is not null)
        {
            _forgotten.Add((step.ProjectId, step.Id));
        }

        step.BaseCommit = null;
        step.CheckpointRef = null;
        step.HandOff = null;
        step.Continuations = 0;
        step.JoinFailures = 0; // FR-637: the count starts again with the step
    }

    /// <summary>After the caller's commit, stops the step if its own job runs it, and removes what it leaves behind.</summary>
    public void Stop(Guid projectId, Guid stepId) => _stopped.Add((projectId, stepId));

    /// <summary>Invalidates <paramref name="steps"/> and forgets their edits (the caller saves).</summary>
    public void Invalidate(IEnumerable<ExecutionStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        foreach (var step in steps.ToList())
        {
            Forget(step);
            step.Status = StepStatus.Invalidated;
        }
    }

    /// <summary>After the caller's commit: stops the steps that run, then removes the checkouts and checkpoints of the forgotten steps.</summary>
    public async Task DropForgottenAsync()
    {
        var stopped = await Task.WhenAll(_stopped.Select(async s => (Step: s, Found: await runs.StopAsync(s.StepId))));
        _forgotten.UnionWith(stopped.Where(s => s.Found != StepStop.LeftAlone).Select(s => s.Step));
        _stopped.Clear();
        foreach (var (projectId, stepId) in _forgotten)
        {
            await DropAsync(projectId, stepId);
        }

        _forgotten.Clear();
    }

    /// <summary>Removes one step's checkout and checkpoint; a failure is logged. Not cancelled: the decision is already saved.</summary>
    public async Task DropAsync(Guid projectId, Guid stepId)
    {
        try
        {
            await checkouts.DropAsync(projectId, stepId, CancellationToken.None);
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
        {
            LogDropFailed(logger, ex, stepId, projectId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove the checkout of step {StepId} of project {ProjectId}; it is removed at the next start")]
    private static partial void LogDropFailed(ILogger logger, Exception exception, Guid stepId, Guid projectId);
}

/// <summary>
/// FR-632: removes the checkouts an earlier process left behind, before the job worker starts (it is registered before the
/// worker, and hosted services start in order). The checkpoints stay, so an interrupted step goes on from its edits. Only on
/// a host that runs jobs.
/// </summary>
public sealed class StepCheckoutStartup(IStepCheckouts checkouts, IOptions<JobOptions> jobs) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (jobs.Value.Enabled)
        {
            await checkouts.RemoveLeftoversAsync(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
