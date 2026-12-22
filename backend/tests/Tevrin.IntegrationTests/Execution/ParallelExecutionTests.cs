using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Rollback;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;
using static Tevrin.IntegrationTests.Support.StepConversations;

namespace Tevrin.IntegrationTests.Execution;

/// <summary>
/// FR-636–FR-638, §4.137 against PostgreSQL and Git: which steps start, how they join, and what stops them. The jobs of steps
/// that run at once are delivered at once; <see cref="StepActors"/> holds a step where a test needs it.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ParallelExecutionTests(TevrinApiFactory factory)
{
    private const string App = "src/App.tsx";
    private const string Secret = "const key = 'AKIAIOSFODNN7EXAMPLE';\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------- FR-636: starting ----------

    [Fact]
    public async Task FR636_FR638_The_specs_example_with_three_at_once()
    {
        using var actors = new StepActors(ExampleEdits);
        var run = await StartAsync(actors, Example(), atOnce: 3);
        using var _ = run.Fixture;

        Assert.Equal([1], await DispatchAsync(run));
        await RunAllAsync(run);
        Assert.Equal([2, 3], await QueuedStepsAsync(run));

        actors.Hold(2);
        actors.Hold(3);
        var (two, three) = (Deliver(run, 2), Deliver(run, 3));
        await actors.HeldAsync(2);
        await actors.HeldAsync(3);
        var steps = await StepsDtoAsync(run);
        Assert.Equal((2, 2), (steps.CurrentStepNumber, steps.RunningStepNumbers.Count));
        Assert.Equal([2, 3], steps.RunningStepNumbers);
        var waits = steps.Steps.Single(s => s.Number == 4).Waits!;
        Assert.Equal((StepWaitKind.Clash, "shares App.tsx with step 3"), (waits.Kind, waits.Reason));
        Assert.Equal([3], waits.Steps);
        Assert.Equal(StepWaitKind.Dependencies, steps.Steps.Single(s => s.Number == 5).Waits!.Kind);

        actors.Release(3);
        await three;
        Assert.Equal([4], await QueuedStepsAsync(run));
        actors.Release(2);
        await two;
        Assert.Equal([4], await QueuedStepsAsync(run));
        await RunAllAsync(run);
        Assert.Equal([5], await QueuedStepsAsync(run));
        await RunAllAsync(run);

        Assert.All(await StepsAsync(run), s => Assert.Equal((StepStatus.Completed, 1), (s.Status, s.Attempt)));
        Assert.Equal([1, 3, 2, 4, 5], await CommittedAsync(run));
        Assert.Single(await LifecycleSeed.EventsAsync(run.App, run.Id, EventTypes.ExecutionCompleted));
    }

    [Fact]
    public async Task FR636_With_one_at_a_time_the_example_runs_in_order_in_jobs_that_name_no_step()
    {
        using var actors = new StepActors(ExampleEdits);
        var run = await StartAsync(actors, Example(), atOnce: 1);
        using var _ = run.Fixture;

        for (var step = 1; step <= 5; step++)
        {
            Assert.Single(await QueuedAsync(run));
            await RunAllAsync(run);
        }

        Assert.Equal([1, 2, 3, 4, 5], actors.Starts.Select(s => s.Step));
        var jobs = (await LifecycleSeed.JobsAsync(run.App, run.Id)).Where(j => j.Type == SdlcJobTypes.Execution).ToList();
        Assert.Equal(5, jobs.Count);
        Assert.All(jobs, j => Assert.Null(j.StepId));
        Assert.Equal([1, 2, 3, 4, 5], await CommittedAsync(run));
    }

    [Fact]
    public async Task FR636_An_older_plan_runs_one_at_a_time_whatever_the_setting()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(2), atOnce: 3, planFields: false);
        using var _ = run.Fixture;

        await RunAllAsync(run);

        Assert.Equal([1], actors.Starts.Select(s => s.Step));
        Assert.Null(Assert.Single(await QueuedAsync(run)).StepId);
    }

    [Fact]
    public async Task FR636_Starting_again_while_steps_run_starts_nothing_twice()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(3), atOnce: 2);
        using var _ = run.Fixture;
        Assert.Equal([1, 2], await DispatchAsync(run));
        actors.Hold(1);
        var one = Deliver(run, 1);
        await actors.HeldAsync(1);

        await PostAsync(run, "pause");
        await PostAsync(run, "resume");
        await DispatchAsync(run);

        Assert.Equal([2], await QueuedStepsAsync(run));
        actors.Release(1);
        await one;
        Assert.Equal([2, 3], await QueuedStepsAsync(run));
    }

    [Fact]
    public async Task FR636_Pausing_lets_running_steps_finish_and_resuming_goes_on()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(3), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        actors.Hold(1);
        actors.Hold(2);
        var running = new[] { Deliver(run, 1), Deliver(run, 2) };
        await actors.HeldAsync(1);
        await actors.HeldAsync(2);

        await PostAsync(run, "pause");
        actors.Release(1);
        actors.Release(2);
        await Task.WhenAll(running);

        Assert.Empty(await QueuedAsync(run));
        Assert.Equal([StepStatus.Completed, StepStatus.Completed, StepStatus.Pending], (await StepsAsync(run)).Select(s => s.Status));
        await PostAsync(run, "resume");
        Assert.Equal([3], await DispatchAsync(run));
    }

    [Fact]
    public async Task FR636_A_queued_step_does_not_start_after_a_pause()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(2), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);

        await PostAsync(run, "pause");
        await RunAllAsync(run);

        Assert.Empty(actors.Starts);
        Assert.All(await StepsAsync(run), s => Assert.Equal((StepStatus.Pending, 0), (s.Status, s.Attempt)));
        Assert.Empty(await QueuedAsync(run));
    }

    [Fact]
    public async Task FR636_A_blocked_step_lets_the_others_finish_and_nothing_new_starts()
    {
        using var actors = new StepActors((step, _) => [Write($"src/part{step}.js", step == 1 ? Secret : $"// {step}\n")]);
        var run = await StartAsync(actors, Independent(3), atOnce: 2);
        using var _ = run.Fixture;
        await ProjectApi.WithDbAsync(run.App, db => db.ExecutionSteps.Where(s => s.ProjectId == run.Id && s.StepNumber == 1)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, StepStatus.Rejected).SetProperty(x => x.Attempt, 3), Ct));
        await DispatchAsync(run);
        actors.Hold(2);
        var two = Deliver(run, 2);
        await actors.HeldAsync(2);

        await Deliver(run, 1);
        Assert.Empty(await QueuedAsync(run));
        actors.Release(2);
        await two;

        Assert.Equal([StepStatus.Blocked, StepStatus.Completed, StepStatus.Pending], (await StepsAsync(run)).Select(s => s.Status));
        Assert.Empty(await QueuedAsync(run));
        Assert.Single(await LifecycleSeed.GatesAsync(run.App, run.Id), g => g.Type == EngineGates.Escalation);
        Assert.Equal(StepWaitKind.BlockedStep, (await StepsDtoAsync(run)).Steps.Single(s => s.Number == 3).Waits!.Kind);
    }

    [Fact]
    public async Task FR636_A_rate_limit_pauses_new_starts_until_the_retry()
    {
        using var actors = new StepActors(Edits) { Crash = (1, 1), CrashStatus = 429 };
        var run = await StartAsync(actors, Independent(3), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        var limited = (await QueuedAsync(run)).Single(j => run.Number(j) == 1);
        await Deliver(run, 1);
        await RequeueAsync(run, limited, DateTimeOffset.UtcNow.AddHours(1)); // as the worker does, with the error the handler gave

        await Deliver(run, 2);

        Assert.Equal([1], await QueuedStepsAsync(run)); // step 3 waits although a place is free
        Assert.Equal(StepWaitKind.RateLimit, (await StepsDtoAsync(run)).Steps.Single(s => s.Number == 3).Waits!.Kind);
        actors.Hold(1, run: 2);
        var retry = Deliver(run, 1);
        await actors.HeldAsync(1, run: 2);
        Assert.Equal([3], await QueuedStepsAsync(run));
        actors.Release(1, run: 2);
        await retry;
    }

    [Fact]
    public async Task FR636_Raising_the_setting_waits_for_the_step_that_runs_one_at_a_time()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(3), atOnce: 1);
        using var _ = run.Fixture;
        actors.Hold(1);
        var one = RunAllAsync(run);
        await actors.HeldAsync(1);

        await SetAtOnceAsync(run, 3);
        Assert.Empty(await QueuedAsync(run));
        actors.Release(1);
        await one;

        Assert.Equal([2, 3], await QueuedStepsAsync(run));
    }

    [Fact]
    public async Task FR636_Lowering_the_setting_to_1_lets_running_steps_finish_and_goes_on_in_order()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(4), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        actors.Hold(1);
        actors.Hold(2);
        var (one, two) = (Deliver(run, 1), Deliver(run, 2));
        await actors.HeldAsync(1);
        await actors.HeldAsync(2);

        await SetAtOnceAsync(run, 1);
        actors.Release(1);
        await one;
        Assert.Empty(await QueuedAsync(run)); // step 2 still runs
        actors.Release(2);
        await two;

        Assert.Null(Assert.Single(await QueuedAsync(run)).StepId);
        await RunAllAsync(run);
        await RunAllAsync(run);
        Assert.Equal([3, 4], actors.Starts.Skip(2).Select(s => s.Step));
    }

    // ---------- FR-637: joining ----------

    [Fact]
    public async Task FR637_Two_steps_that_finish_together_make_two_commits_and_start_the_next_once()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, [.. Independent(2), Step(3, [1, 2], "src/part3.js")], atOnce: 3);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        actors.Hold(1);
        actors.Hold(2);
        var running = new[] { Deliver(run, 1), Deliver(run, 2) };
        await actors.HeldAsync(1);
        await actors.HeldAsync(2);

        actors.Release(1);
        actors.Release(2);
        await Task.WhenAll(running);

        Assert.Equal([1, 2], (await CommittedAsync(run)).Order());
        Assert.Equal("// 1.1\n", await ReadAsync(run, "src/part1.js"));
        Assert.Equal("// 2.1\n", await ReadAsync(run, "src/part2.js"));
        Assert.Equal([3], await QueuedStepsAsync(run));
        await RunAllAsync(run);
        Assert.Single(await LifecycleSeed.EventsAsync(run.App, run.Id, EventTypes.ExecutionCompleted));
    }

    [Fact]
    public async Task FR637_A_change_that_no_longer_fits_is_made_again_and_then_alone_without_using_a_retry()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, [.. Independent(2), Step(3, [2], "src/part3.js")], atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        actors.Hold(2);
        var two = Deliver(run, 2);
        await actors.HeldAsync(2);

        // Once: somebody else writes the same file meanwhile. Step 1 is still queued, so step 2 gets the free place again.
        actors.Hold(1);
        var one = Deliver(run, 1);
        await actors.HeldAsync(1);
        await CommitAsync(run, "src/part2.js", "// somebody else\n");
        actors.Hold(2, run: 2);
        actors.Release(2);
        await two;
        var step = await StepAsync(run, 2);
        Assert.Equal((StepStatus.Pending, 0, 1, (string?)null), (step.Status, step.Attempt, step.JoinFailures, step.CheckpointRef));
        Assert.Equal([2], await QueuedStepsAsync(run));

        // Twice: it has to wait until nothing else runs.
        two = Deliver(run, 2);
        await actors.HeldAsync(2, run: 2);
        await CommitAsync(run, "src/part2.js", "// somebody else again\n");
        actors.Release(2, run: 2);
        await two;
        Assert.Equal(2, (await StepAsync(run, 2)).JoinFailures);
        Assert.Empty(await QueuedStepsAsync(run)); // step 1 still runs
        actors.Release(1);
        await one;
        Assert.Equal([2], await QueuedStepsAsync(run));
        await RunAllAsync(run);

        step = await StepAsync(run, 2);
        Assert.Equal((StepStatus.Completed, 1, 0), (step.Status, step.Attempt, step.JoinFailures));
        Assert.Equal("// 2.3\n", await ReadAsync(run, "src/part2.js"));
        var attempts = await ProjectApi.ReadAsync<List<StepAttemptDto>>(
            await run.Fixture.Viewer.Client.GetAsync(new Uri($"{run.Fixture.Path}/execution/steps/{step.Id}/attempts", UriKind.Relative), Ct));
        Assert.Equal([StepAttemptOutcome.Error, StepAttemptOutcome.Error, StepAttemptOutcome.Accepted], attempts.Select(a => a.Outcome));
    }

    [Fact]
    public async Task FR637_A_change_that_does_not_fit_even_alone_is_a_rejected_attempt_and_can_block_the_step()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(1), atOnce: 2);
        using var _ = run.Fixture;
        await ProjectApi.WithDbAsync(run.App, db => db.ExecutionSteps.Where(s => s.ProjectId == run.Id).ExecuteUpdateAsync(
            s => s.SetProperty(x => x.Status, StepStatus.Rejected).SetProperty(x => x.Attempt, 3).SetProperty(x => x.JoinFailures, 2), Ct));
        await DispatchAsync(run);
        actors.Hold(1);
        var one = Deliver(run, 1);
        await actors.HeldAsync(1);
        await CommitAsync(run, "src/part1.js", "// somebody else\n");

        actors.Release(1);
        await one;

        var step = await StepAsync(run, 1);
        Assert.Equal((StepStatus.Blocked, (string?)null, (string?)null), (step.Status, step.CheckpointRef, step.BaseCommit));
        Assert.Contains(step.Violations!, v => v.Severity == ViolationSeverity.Error);
        Assert.Single(await LifecycleSeed.GatesAsync(run.App, run.Id), g => g.Type == EngineGates.Escalation);
        Assert.Empty(await QueuedAsync(run));
    }

    // ---------- §4.137: stopping, failures, restarts ----------

    [Fact]
    public async Task FR637_A_rollback_stops_every_running_step_and_removes_its_worktree()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(3), atOnce: 2);
        using var _ = run.Fixture;
        (Phase From, Phase To)[] history = [(Phase.Refinement, Phase.Specification), (Phase.Specification, Phase.Planning), (Phase.Planning, Phase.Execution)];
        for (var i = 0; i < history.Length; i++)
        {
            await LifecycleSeed.AddTransitionAsync(run.App, run.Id, history[i].From, history[i].To, i + 2, DateTimeOffset.UtcNow.AddHours(-1).AddMinutes(i));
        }

        await DispatchAsync(run);
        actors.Hold(1);
        actors.Hold(2);
        var running = new[] { Deliver(run, 1), Deliver(run, 2) };
        await actors.HeldAsync(1);
        await actors.HeldAsync(2);

        // The Fake model can't be interrupted, so it is let go once the rollback is saved and waits for the steps to leave.
        var rollback = run.Fixture.Owner.Client.PostAsJsonAsync($"{run.Fixture.Path}/rollback", new { targetCheckpoint = 3, reason = "Plan again" }, Ct);
        while ((await LifecycleSeed.ProjectAsync(run.App, run.Id)).CurrentPhase == Phase.Execution && !rollback.IsCompleted)
        {
            await Task.Yield();
        }

        actors.Release(1);
        actors.Release(2);
        var rolledBack = await ProjectApi.ReadAsync<RollbackDto>(await rollback);
        await Task.WhenAll(running);

        Assert.Equal(2, rolledBack.CancelledJobIds.Count);
        Assert.All(await StepsAsync(run), s => Assert.Equal((StepStatus.Pending, 0, (string?)null), (s.Status, s.Attempt, s.CommitSha)));
        Assert.Empty(await CommittedAsync(run));
        Assert.Empty(await QueuedAsync(run));
        Assert.DoesNotContain(await AgentJobs.RunsAsync(run.App, run.Id), r => r.Status == AgentRunStatus.Running);
        Assert.Single((await GitAsync(run, "worktree", "list", "--porcelain")).Split('\n'), l => l.StartsWith("worktree ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR636_A_dead_lettered_step_leaves_the_others_alone_and_its_retry_runs_only_that_step()
    {
        using var actors = new StepActors(Edits) { Crash = (1, 1) };
        var run = await StartAsync(actors, Independent(3), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        actors.Hold(2);
        var two = Deliver(run, 2);
        await actors.HeldAsync(2);
        var dead = (await QueuedAsync(run)).Single(j => run.Number(j) == 1);

        await Deliver(run, 1);
        await EndAsync(run, dead);
        Assert.Equal((StepStatus.Rejected, StepStatus.InProgress), ((await StepAsync(run, 1)).Status, (await StepAsync(run, 2)).Status));
        actors.Release(2);
        await two;
        Assert.Empty(await QueuedAsync(run)); // as one at a time: execution stops until somebody acts

        await using (var scope = run.App.Services.CreateAsyncScope())
        {
            var retried = await scope.ServiceProvider.GetRequiredService<DeadLetterService>().RetryAsync(dead.Id, Ct);
            Assert.Equal(dead.StepId, retried.Value.StepId);
        }

        await RunAllAsync(run);
        Assert.Equal(StepStatus.Completed, (await StepAsync(run, 1)).Status);
        Assert.Equal([3], await QueuedStepsAsync(run));
    }

    [Fact]
    public async Task FR636_FR632_After_a_restart_each_interrupted_step_goes_on_from_its_own_edits()
    {
        using var actors = new StepActors(Edits) { Crash = (1, 1) };
        var run = await StartAsync(actors, Independent(2), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        var interrupted = (await QueuedAsync(run)).Single(j => run.Number(j) == 1);
        await Deliver(run, 1);
        await RequeueAsync(run, interrupted, DateTimeOffset.UtcNow);
        await run.App.Services.GetRequiredService<IStepCheckouts>().RemoveLeftoversAsync(Ct);

        await RunAllAsync(run);

        Assert.All(await StepsAsync(run), s => Assert.Equal((StepStatus.Completed, 1), (s.Status, s.Attempt)));
        Assert.Equal([1, 2], (await CommittedAsync(run)).Order());
    }

    // ---------- helpers ----------

    private sealed record Started(WebApplicationFactory<Program> App, ProjectFixture Fixture, IReadOnlyDictionary<Guid, int> Numbers)
    {
        public Guid Id => Fixture.Project.Id;

        public int? Number(Job job) => job.StepId is { } id ? Numbers[id] : null;
    }

    private static PlanStep Step(int number, int[] dependencies, string path, FileAction action = FileAction.Create) =>
        new(number, $"Part {number}", StepActors.Task(number), [new DeclaredFile(path, action)], dependencies);

    private static PlanStep[] Independent(int count) => [.. Enumerable.Range(1, count).Select(n => Step(n, [], $"src/part{n}.js"))];

    /// <summary>§4.137's example: 3 and 4 both change App.tsx.</summary>
    private static PlanStep[] Example() =>
    [
        Step(1, [], App),
        Step(2, [1], "src/part2.js"),
        Step(3, [1], App, FileAction.Modify),
        Step(4, [1], App, FileAction.Modify),
        Step(5, [2, 3, 4], "src/part5.js"),
    ];

    /// <summary>Each step writes its number and run into its file.</summary>
    private static FakeToolCall[] ExampleEdits(int step, int run) => [Write(step is 2 or 5 ? $"src/part{step}.js" : App, $"// {step}.{run}\n")];

    private static FakeToolCall[] Edits(int step, int run) => [Write($"src/part{step}.js", $"// {step}.{run}\n")];

    /// <summary>A project in execution with <paramref name="plan"/> locked, started: the job that names no step is queued.</summary>
    private async Task<Started> StartAsync(StepActors actors, PlanStep[] plan, int atOnce, bool planFields = true)
    {
        var app = WithConversation(factory, actors);
        var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;
        await LifecycleSeed.SetProjectAsync(factory, id, Phase.Execution, 4, ApprovalMode.Advisory);
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.ProjectRequest, content: "# Parts\n\n## Summary\nMake parts.");
        await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.TechnicalSpecification, content: "# Spec\n\n## Functional Requirements\n### FR-1 Parts\nMake them.\n");
        var artifact = await LifecycleSeed.AddArtifactAsync(factory, id, SdlcArtifacts.ImplementationPlan, content: PlanDocument.Render(SdlcArtifacts.ImplementationPlan, plan));
        var steps = plan.Select(p => new ExecutionStep
        {
            ProjectId = id,
            PlanArtifactId = artifact.Id,
            StepNumber = p.Number,
            Title = p.Title,
            Task = p.Task,
            DeclaredFiles = p.Files,
            Dependencies = p.Dependencies,
            Covers = ["FR-1"],
            Reads = planFields ? [] : null,
            Status = StepStatus.Pending,
        }).ToList();
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.ExecutionSteps.AddRange(steps);
            await db.SaveChangesAsync(Ct);
            return await db.Projects.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.MaxParallelSteps, atOnce), Ct);
        });
        var run = new Started(app, fixture, steps.ToDictionary(s => s.Id, s => s.StepNumber));
        await PostAsync(run, "start");
        return run;
    }

    private static async Task SetAtOnceAsync(Started run, int atOnce) =>
        await ProjectApi.ReadAsync<ProjectDto>(await ProjectApi.PatchAsync(run.Fixture.Owner.Client, run.Fixture.Path, new { maxParallelSteps = atOnce }));

    private static async Task PostAsync(Started run, string action) =>
        await ProjectApi.ReadAsync<ExecutionStateDto>(
            await run.Fixture.Contributor.Client.PostAsJsonAsync($"{run.Fixture.Path}/execution/{action}", new { }, Ct), HttpStatusCode.Accepted);

    private static async Task<List<Job>> QueuedAsync(Started run) =>
        [.. (await LifecycleSeed.JobsAsync(run.App, run.Id)).Where(j => j.Type == SdlcJobTypes.Execution && j.Status == JobStatus.Queued)];

    /// <summary>The numbers of the steps with a queued job, and that no other execution job is queued.</summary>
    private static async Task<List<int>> QueuedStepsAsync(Started run) => [.. (await QueuedAsync(run)).Select(j => run.Number(j)!.Value).Order()];

    /// <summary>Delivers the job that names no step; the steps that have a queued job afterwards.</summary>
    private static async Task<List<int>> DispatchAsync(Started run)
    {
        await AgentJobs.RunAsync(run.App, (await QueuedAsync(run)).Single(j => j.StepId is null));
        return await QueuedStepsAsync(run);
    }

    /// <summary>Delivers the queued job of a step on another thread, as the worker does.</summary>
    private static async Task Deliver(Started run, int number)
    {
        var job = (await QueuedAsync(run)).Single(j => run.Number(j) == number);
        await Task.Run(() => AgentJobs.RunAsync(run.App, job), Ct);
    }

    /// <summary>Delivers every execution job that is queued now, at once.</summary>
    private static async Task RunAllAsync(Started run) =>
        await Task.WhenAll((await QueuedAsync(run)).Select(job => Task.Run(() => AgentJobs.RunAsync(run.App, job), Ct)));

    /// <summary>Puts a failed job back as the worker does for a retry, with the error its handler gave.</summary>
    private static Task<int> RequeueAsync(Started run, Job job, DateTimeOffset runAfter) =>
        ProjectApi.WithDbAsync(run.App, db => db.Jobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(
            s => s.SetProperty(j => j.Status, JobStatus.Queued).SetProperty(j => j.RunAfter, runAfter).SetProperty(j => j.CompletedAt, (DateTimeOffset?)null), Ct));

    /// <summary>Like the worker after a dead letter: its ended hooks.</summary>
    private static async Task EndAsync(Started run, Job job)
    {
        await using var scope = run.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        foreach (var hook in scope.ServiceProvider.GetServices<IJobEndedHook>())
        {
            await hook.OnJobEndedAsync(db, new JobEnded(job.Id, job.Type, run.Id, DeadLettered: true, ErrorCodes.ProviderError, job.StepId), Ct);
        }

        await db.SaveChangesAsync(Ct);
    }

    private static Task<List<ExecutionStep>> StepsAsync(Started run) =>
        ProjectApi.WithDbAsync(run.App, db => db.ExecutionSteps.AsNoTracking().Where(s => s.ProjectId == run.Id).OrderBy(s => s.StepNumber).ToListAsync(Ct));

    private static async Task<ExecutionStep> StepAsync(Started run, int number) => (await StepsAsync(run)).Single(s => s.StepNumber == number);

    private static async Task<ExecutionStepsDto> StepsDtoAsync(Started run) =>
        await ProjectApi.ReadAsync<ExecutionStepsDto>(await run.Fixture.Viewer.Client.GetAsync(new Uri($"{run.Fixture.Path}/execution/steps", UriKind.Relative), Ct));

    private static Task<string> BranchAsync(Started run) =>
        ProjectApi.WithDbAsync(run.App, db => db.ReleaseVersions.AsNoTracking().Where(v => v.ProjectId == run.Id && v.BranchName != null).Select(v => v.BranchName!).SingleAsync(Ct));

    private static async Task<string> GitAsync(Started run, params string[] arguments)
    {
        var root = run.App.Services.GetRequiredService<IWorkingCopies>().PathFor(run.Id);
        var result = await run.App.Services.GetRequiredService<IGitCli>().RunAsync(root, arguments, Ct);
        Assert.True(result.Succeeded, result.StandardError);
        return result.StandardOutput;
    }

    /// <summary>The numbers of the steps with a commit on the branch, oldest first, by their trailers.</summary>
    private static async Task<List<int>> CommittedAsync(Started run)
    {
        var log = await GitAsync(run, "log", "--reverse", "--format=%B", await BranchAsync(run), "--");
        return [.. log.Split('\n').SelectMany(line => run.Numbers.Where(n => line.Trim() == CodeGeneration.StepTrailerLine(n.Key)).Select(n => n.Value))];
    }

    private static async Task CommitAsync(Started run, string path, string content)
    {
        var id = Guid.CreateVersion7();
        await run.App.Services.GetRequiredService<IWorkingCopies>().CommitStepAsync(
            run.Id, await BranchAsync(run), id, [new ProducedFile(path, content)], CodeGeneration.CommitMessage(0, "Elsewhere", [path], id), Ct);
    }

    private static async Task<string?> ReadAsync(Started run, string path)
    {
        var copies = run.App.Services.GetRequiredService<IWorkingCopies>();
        var head = await copies.ResolveCommitAsync(run.Id, $"refs/heads/{await BranchAsync(run)}", Ct);
        return (await copies.ReadTextAtCommitAsync(run.Id, head!, [path], 1_000_000, Ct)).GetValueOrDefault(path);
    }
}
