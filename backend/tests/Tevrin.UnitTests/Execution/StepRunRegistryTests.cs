using Microsoft.Extensions.Logging.Abstractions;
using Tevrin.Api.Agents;
using Tevrin.Api.Features.Execution;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-636, FR-637, §4.137: what steps that run at once share in the process: their stop, their turn to join, their tokens.</summary>
public class StepRunRegistryTests
{
    private readonly StepRunRegistry _registry = new(NullLogger<StepRunRegistry>.Instance);
    private readonly Guid _project = Guid.NewGuid();
    private readonly Guid _step = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR637_Stopping_a_step_cancels_it_and_waits_until_it_has_left()
    {
        var run = await _registry.EnterAsync(_project, _step, Ct);

        var stopping = _registry.StopAsync(_step);

        Assert.True(run.Token.IsCancellationRequested);
        Assert.True(run.Stopped);
        Assert.False(stopping.IsCompleted);
        run.Dispose();
        Assert.Equal(StepStop.Stopped, await stopping);
        Assert.Equal(StepStop.NotRunning, await _registry.StopAsync(_step));
    }

    [Fact]
    public async Task FR636_The_job_that_runs_one_step_at_a_time_keeps_others_out_and_is_not_stopped()
    {
        var run = await _registry.EnterAsync(_project, _step, Ct, stoppable: false);
        var stepJob = _registry.EnterAsync(_project, _step, Ct);

        Assert.Equal(StepStop.LeftAlone, await _registry.StopAsync(_step));
        await _registry.StopProjectAsync(_project);
        Assert.False(run.Token.IsCancellationRequested);
        Assert.False(stepJob.IsCompleted);

        run.Dispose();
        (await stepJob).Dispose();
    }

    [Fact]
    public async Task FR637_Stopping_a_project_leaves_other_projects_alone()
    {
        var mine = await _registry.EnterAsync(_project, _step, Ct);
        using var other = await _registry.EnterAsync(Guid.NewGuid(), Guid.NewGuid(), Ct);

        var stopping = _registry.StopProjectAsync(_project);
        mine.Dispose();
        await stopping;

        Assert.True(mine.Stopped);
        Assert.False(other.Stopped);
    }

    [Fact]
    public async Task FR636_A_second_run_of_a_step_waits_for_the_first_to_leave()
    {
        var first = await _registry.EnterAsync(_project, _step, Ct);
        var second = _registry.EnterAsync(_project, _step, Ct);
        Assert.False(second.IsCompleted);

        first.Dispose();

        using var run = await second;
        Assert.False(run.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task FR636_The_jobs_own_cancellation_is_not_a_stop()
    {
        using var job = new CancellationTokenSource();
        using var run = await _registry.EnterAsync(_project, _step, job.Token);

        await job.CancelAsync();

        Assert.True(run.Token.IsCancellationRequested);
        Assert.False(run.Stopped);
    }

    [Fact]
    public async Task FR637_Steps_of_one_project_join_one_at_a_time()
    {
        var turns = new StepJoinTurns();
        var first = await turns.EnterAsync(_project, Ct);
        var second = turns.EnterAsync(_project, Ct);
        using var elsewhere = await turns.EnterAsync(Guid.NewGuid(), Ct);
        Assert.False(second.IsCompleted);

        first.Dispose();
        first.Dispose(); // once is enough

        using var turn = await second;
        Assert.False(turns.EnterAsync(_project, Ct).IsCompleted);
    }

    [Fact]
    public void FR636_The_budget_counts_the_tokens_of_the_projects_other_running_steps()
    {
        var live = new LiveTokenUse();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        live.Report(Guid.NewGuid(), Guid.NewGuid(), 7_000);

        Assert.Equal(0, live.Report(_project, first, 1_000));
        Assert.Equal(1_000, live.Report(_project, second, 500));
        Assert.Equal(500, live.Report(_project, first, 2_000));
        live.Remove(first);
        Assert.Equal(0, live.Report(_project, second, 900));
    }
}
