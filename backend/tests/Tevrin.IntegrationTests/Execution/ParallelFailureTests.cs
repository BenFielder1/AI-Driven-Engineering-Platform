using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Rollback;
using Tevrin.Domain.Common;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Artifacts;
using Tevrin.IntegrationTests.Support;
using static Tevrin.IntegrationTests.Support.ParallelRuns;
using static Tevrin.IntegrationTests.Support.StepConversations;

namespace Tevrin.IntegrationTests.Execution;

/// <summary>
/// FR-636–FR-638, §4.137, §9.3: steps that run at once while a plan is replaced, a project deleted, a job repeated or lost, the
/// disk full or the branch moved, and one run through the real <see cref="JobWorker"/>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ParallelFailureTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------- a replaced plan, a deleted project ----------

    [Fact]
    public async Task FR636_FR637_Replacing_the_plan_stops_the_running_steps_and_the_last_to_end_starts_the_new_plan()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(3), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        var jobs = await QueuedAsync(run);
        actors.Hold(1);
        actors.Hold(2);
        var running = new[] { Deliver(run, 1), Deliver(run, 2) };
        await actors.HeldAsync(1);
        await actors.HeldAsync(2);

        var replaced = await ReplacePlanAsync(run, 3, () => ReleaseStoppedAsync(actors, 1, 2));
        await Task.WhenAll(running);

        Assert.Empty(await CommittedAsync(run));
        Assert.Equal((0, string.Empty), (await WorktreesAsync(run), await CheckpointsAsync(run)));
        Assert.Equal(JobStatus.Failed, await JobStatusAsync(run, jobs[0].Id));

        // While one of them hasn't ended yet, the new plan waits for it.
        await SetJobAsync(run, jobs[1].Id, JobStatus.Running);
        await EndAsync(replaced, jobs[0]);
        Assert.Empty(await QueuedAsync(replaced));
        await SetJobAsync(run, jobs[1].Id, JobStatus.Failed);
        await EndAsync(replaced, jobs[1]);
        Assert.Equal([1, 2], await QueuedStepsAsync(replaced));
    }

    [Fact]
    public async Task FR636_FR632_Replacing_the_plan_removes_the_edits_of_a_step_that_waits_for_its_retry()
    {
        using var actors = new StepActors(Edits) { Crash = (1, 1) };
        var run = await StartAsync(actors, Independent(2), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        var waiting = (await QueuedAsync(run)).Single(j => run.Number(j) == 1);
        await Deliver(run, 1);
        await RequeueAsync(run, waiting, DateTimeOffset.UtcNow.AddHours(1));
        Assert.Equal(1, await WorktreesAsync(run));
        Assert.NotEqual(string.Empty, await CheckpointsAsync(run));

        await ReplacePlanAsync(run, 1);

        Assert.Equal((0, string.Empty), (await WorktreesAsync(run), await CheckpointsAsync(run)));
        Assert.Equal(JobStatus.Cancelled, await JobStatusAsync(run, waiting.Id));
    }

    [Fact]
    public async Task FR636_FR637_Jobs_of_a_replaced_plan_whose_leases_expire_together_still_start_the_new_plan()
    {
        // Only the new plan's steps run here, so the calls write the files that plan declares (AddPlanDraftAsync).
        using var actors = new StepActors((step, _) => [Write($"src/new{step}.js", $"// {step}\n")]);
        var run = await StartAsync(actors, Independent(2), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        var lost = (await QueuedAsync(run)).Select(j => j.Id).ToList();
        await ProjectApi.WithDbAsync(run.App, db => db.Jobs.Where(j => lost.Contains(j.Id)).ExecuteUpdateAsync(
            s => s.SetProperty(j => j.Status, JobStatus.Running).SetProperty(j => j.Attempts, 4)
                .SetProperty(j => j.LockedBy, "a lost host").SetProperty(j => j.LockedAt, DateTimeOffset.UtcNow.AddHours(-1)), Ct));
        var replaced = await ReplacePlanAsync(run, 3);
        Assert.Empty(await QueuedAsync(replaced));

        // One poll: both jobs end in one transaction, and what that starts is claimed.
        var worker = await WorkerAsync(run, concurrency: 2);
        Assert.Equal(2, await worker.RunOnceAsync(Ct));

        foreach (var job in lost)
        {
            Assert.Equal(JobStatus.Dead, await JobStatusAsync(run, job));
        }

        Assert.Equal(
            [StepStatus.Completed, StepStatus.Completed, StepStatus.Pending],
            (await StepsAsync(run)).Where(s => replaced.Numbers.ContainsKey(s.Id)).Select(s => s.Status));
        Assert.Equal([3], await QueuedStepsAsync(replaced));
    }

    [Fact]
    public async Task FR637_A_rollback_that_ends_a_job_of_a_replaced_plan_starts_nothing()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(1), atOnce: 2);
        using var _ = run.Fixture;
        await AddHistoryAsync(run);
        await DispatchAsync(run);
        var elsewhere = Assert.Single(await QueuedAsync(run));
        await SetJobAsync(run, elsewhere.Id, JobStatus.Running); // on another host, so nothing here ends it
        var replaced = await ReplacePlanAsync(run, 2);

        await ProjectApi.ReadAsync<RollbackDto>(
            await run.Fixture.Owner.Client.PostAsJsonAsync($"{run.Fixture.Path}/rollback", new { targetCheckpoint = 3, reason = "Plan again" }, Ct));

        Assert.Equal(JobStatus.Cancelled, await JobStatusAsync(run, elsewhere.Id));
        Assert.DoesNotContain(await LifecycleSeed.JobsAsync(run.App, run.Id), j => j.StepId is { } step && replaced.Numbers.ContainsKey(step));
        Assert.Empty(await QueuedAsync(replaced));
        Assert.Empty(actors.Starts);
    }

    [Fact]
    public async Task FR636_FR637_An_approval_waits_for_the_project_before_it_locks_any_step()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(2), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        var draft = await AddPlanDraftAsync(run, 1);
        await using var scope = run.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await ProjectExecutionLock.TakeAsync(db, run.Id, Ct);

        var approval = ArtifactApi.DecideAsync(run.Fixture.Owner.Client, run.Id, draft.Id, "approve");
        while (!await db.Database.SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pg_backend_pid() = ANY (pg_blocking_pids(pid))) AS "Value" """).SingleAsync(Ct))
        {
            Assert.False(approval.IsCompleted);
            await Task.Yield();
        }

        // What a step's job does under the lock. If the approval had locked the steps already, this would fail (55P03).
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM execution_steps WHERE project_id = {run.Id} FOR UPDATE NOWAIT", Ct);
        await transaction.CommitAsync(Ct);
        await ArtifactApi.ReadAsync(await approval);

        Assert.All(await StepsAsync(run), s => Assert.Equal(s.PlanArtifactId == draft.Id ? StepStatus.Pending : StepStatus.Invalidated, s.Status));
        Assert.Empty(await QueuedAsync(run)); // both step jobs were cancelled
    }

    [Fact]
    public async Task FR637_Deleting_a_project_stops_its_running_steps_and_removes_their_worktrees()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(2), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        actors.Hold(1);
        actors.Hold(2);
        var running = new[] { Deliver(run, 1), Deliver(run, 2) };
        await actors.HeldAsync(1);
        await actors.HeldAsync(2);
        var root = run.App.Services.GetRequiredService<IWorkingCopies>().PathFor(run.Id);
        Assert.True(Directory.Exists(root));
        var checkouts = Path.Combine(factory.WorkspacesRoot, ".steps", run.Id.ToString("N"));
        Assert.Equal(2, Directory.GetDirectories(checkouts).Length);

        var deletion = run.Fixture.Owner.Client.DeleteAsync(new Uri(run.Fixture.Path, UriKind.Relative), Ct);
        await ReleaseStoppedAsync(actors, 1, 2);
        Assert.Equal(HttpStatusCode.NoContent, (await deletion).StatusCode);
        await Task.WhenAll(running);

        // Only this project's folders: the host also has the checkouts that other tests' unfinished steps keep.
        Assert.False(Directory.Exists(root));
        Assert.False(Directory.Exists(checkouts), $"Left behind: {(Directory.Exists(checkouts) ? string.Join(", ", Directory.GetFileSystemEntries(checkouts)) : "nothing")}");
        Assert.Equal(2, actors.Starts.Count);
    }

    [Fact]
    public async Task FR637_A_step_whose_project_another_host_deleted_ends_quietly()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(1), atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        actors.Hold(1);
        var running = Deliver(run, 1);
        await actors.HeldAsync(1);

        // Nothing tells this host, so the step works on and fails when it saves its paid call.
        Assert.Equal(1, await ProjectApi.WithDbAsync(run.App, db => db.Projects.Where(p => p.Id == run.Id).ExecuteDeleteAsync(Ct)));
        actors.Release(1);
        await running;

        var step = run.Numbers.Single().Key.ToString();
        Assert.Single(factory.Logs.Entries, l => l.Message.Contains(step, StringComparison.Ordinal) && l.Message.EndsWith("its project was deleted", StringComparison.Ordinal));
    }

    // ---------- starting ----------

    [Fact]
    public async Task FR636_FR638_After_a_step_failed_for_good_start_goes_on_while_another_step_still_runs()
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

        Assert.Empty(await QueuedAsync(run));
        var waits = (await StepsDtoAsync(run)).Steps.Single(s => s.Number == 3).Waits!;
        Assert.Equal((StepWaitKind.OnHold, "execution stopped because step 1 failed; start it again to go on"), (waits.Kind, waits.Reason));
        Assert.Equal([1], waits.Steps);

        await PostAsync(run, "start");
        await PostAsync(run, "start"); // the first start cleared it, so this one adds nothing
        Assert.Equal([1], await DispatchAsync(run));
        Assert.Equal(StepWaitKind.Limit, (await StepsDtoAsync(run)).Steps.Single(s => s.Number == 3).Waits!.Kind);
        actors.Release(2);
        await two;
        Assert.Equal([1, 3], await QueuedStepsAsync(run));
    }

    [Fact]
    public async Task FR636_FR638_Below_1_GB_free_steps_run_one_at_a_time_and_say_why()
    {
        var disk = new FixedDisk(ParallelSteps.MinFreeDiskBytes - 1);
        using var actors = new StepActors(Edits);
        var run = await ParallelRuns.StartAsync(factory, actors, Independent(3), atOnce: 3, services: s => s.AddSingleton<IWorkspaceDisk>(disk));
        using var _ = run.Fixture;

        Assert.Equal([1], await DispatchAsync(run));
        var waits = (await StepsDtoAsync(run)).Steps.Single(s => s.Number == 2).Waits!;
        Assert.Equal((StepWaitKind.DiskSpace, "less than 1 GB of disk space is free, so steps run one at a time"), (waits.Kind, waits.Reason));
        await RunAllAsync(run);
        Assert.Equal([2], await QueuedStepsAsync(run));

        disk.Free = ParallelSteps.MinFreeDiskBytes;
        await RunAllAsync(run);
        Assert.Equal([3], await QueuedStepsAsync(run));
        Assert.Equal([1, 2], await CommittedAsync(run));
    }

    [Fact]
    public async Task FR636_A_retried_dead_letter_does_not_work_on_a_step_beside_the_job_that_already_does()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(2), atOnce: 1);
        using var _ = run.Fixture;
        actors.Hold(1);
        var one = RunAllAsync(run);
        await actors.HeldAsync(1);
        var dead = await AddDeadStepJobAsync(run, 1);
        await RetryAsync(run, dead);

        // The same process: it waits for the step to be left, and finds it done. Without that it would run the step now.
        var retried = Deliver(run, 1);
        var step = run.Numbers.Single(n => n.Value == 1).Key.ToString();
        while (!factory.Logs.Entries.Any(l => l.Category == typeof(StepRunRegistry).FullName && l.Message.Contains(step, StringComparison.Ordinal)))
        {
            Assert.False(retried.IsCompleted);
            await Task.Yield();
        }

        actors.Release(1);
        await Task.WhenAll(one, retried);

        Assert.Equal([1], actors.Starts.Select(s => s.Step));
        Assert.Equal([1], await CommittedAsync(run));
        Assert.Equal((StepStatus.Completed, 1), ((await StepAsync(run, 1)).Status, (await StepAsync(run, 1)).Attempt));
        Assert.Null(Assert.Single(await QueuedAsync(run)).StepId);
    }

    [Fact]
    public async Task FR636_A_step_job_asks_again_later_while_a_job_without_a_step_runs_on_another_host_and_then_goes_on()
    {
        using var actors = new StepActors(Edits);
        var run = await StartAsync(actors, Independent(2), atOnce: 1);
        using var _ = run.Fixture;
        var elsewhere = Assert.Single(await QueuedAsync(run));
        await SetJobAsync(run, elsewhere.Id, JobStatus.Running);
        await ProjectApi.WithDbAsync(run.App, db => db.ExecutionSteps.Where(s => s.ProjectId == run.Id && s.StepNumber == 1)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, StepStatus.InProgress).SetProperty(x => x.Attempt, 1), Ct));
        await RetryAsync(run, await AddDeadStepJobAsync(run, 1));

        await Deliver(run, 1);

        Assert.Empty(actors.Starts);
        Assert.Equal((StepStatus.InProgress, 1), ((await StepAsync(run, 1)).Status, (await StepAsync(run, 1)).Attempt));
        var waiting = Assert.Single(await QueuedAsync(run));
        Assert.Equal((1, 0), (run.Number(waiting), waiting.Attempts)); // the wait isn't an attempt
        Assert.True(waiting.RunAfter > waiting.CreatedAt);

        // That job only started others, or was lost: the step isn't left in progress without a job.
        await SetJobAsync(run, elsewhere.Id, JobStatus.Succeeded);
        await Deliver(run, 1);
        Assert.Equal((StepStatus.Completed, 1), ((await StepAsync(run, 1)).Status, (await StepAsync(run, 1)).Attempt));
        Assert.Equal([1], await CommittedAsync(run));
    }

    // ---------- joining ----------

    [Fact]
    public async Task FR637_A_join_that_waits_for_the_working_copy_does_not_hold_the_project()
    {
        Started? started = null;
        (bool Waited, bool ProjectFree)? seen = null;
        using var actors = new StepActors(Edits);
        var run = await ParallelRuns.StartAsync(factory, actors, Independent(1), atOnce: 2, services: s => InterceptedCheckouts.Use(s, async (inner, join) =>
        {
            // Somebody else has the working copy's lock, as during a push.
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var other = Guid.CreateVersion7();
            var holder = inner.JoinAsync(
                started!.Id, await BranchAsync(started), other, new string('a', 40), CodeGeneration.CommitMessage(0, "Elsewhere", ["x"], other), Ct, null, async _ =>
                {
                    await done.Task;
                    return new StepJoinResult(StepJoinStatus.BranchMoved, null, []);
                });
            var joining = join();
            seen = (!joining.IsCompleted, await IsProjectFreeAsync(started));
            done.SetResult();
            await holder;
            return await joining;
        }));
        started = run;
        using var _ = run.Fixture;
        await DispatchAsync(run);

        await RunAllAsync(run);

        Assert.Equal((true, true), seen);
        Assert.Equal([1], await CommittedAsync(run));
        Assert.Equal(StepStatus.Completed, (await StepAsync(run, 1)).Status);
    }

    [Fact]
    public async Task FR637_A_crash_between_the_commit_and_the_save_completes_the_step_from_its_commit()
    {
        var crashed = false;
        using var actors = new StepActors(Edits);
        var run = await ParallelRuns.StartAsync(factory, actors, Independent(2), atOnce: 2, services: s => InterceptedCheckouts.Use(s, async (_, join) =>
        {
            var joined = await join();
            if (!crashed)
            {
                crashed = true;
                throw new HostLostException();
            }

            return joined;
        }));
        using var _ = run.Fixture;
        await DispatchAsync(run);
        var job = (await QueuedAsync(run)).Single(j => run.Number(j) == 1);

        await Assert.ThrowsAsync<HostLostException>(() => Deliver(run, 1));
        Assert.Equal([1], await CommittedAsync(run));
        Assert.Equal(StepStatus.InProgress, (await StepAsync(run, 1)).Status);
        await RequeueAsync(run, job, DateTimeOffset.UtcNow);
        await RunAllAsync(run);

        Assert.All(await StepsAsync(run), s => Assert.Equal((StepStatus.Completed, 1), (s.Status, s.Attempt)));
        Assert.Equal([1, 2], (await CommittedAsync(run)).Order());
        Assert.Single(actors.Starts, s => s.Step == 1);
    }

    [Fact]
    public async Task FR637_A_change_the_Guardian_refuses_on_the_moved_branch_is_rejected_and_not_committed()
    {
        static string Lines(string first, string last) => $"{first}\n// b\n// c\n// d\n// e\n// f\n{last}\n";
        using var actors = new StepActors((step, _) => [Write("src/part1.js", Lines("// a", step == 1 ? "// g" : "// step 2"))]);
        var run = await StartAsync(actors, [Step(1, [], "src/part1.js"), Step(2, [1], "src/part1.js", FileAction.Modify)], atOnce: 2);
        using var _ = run.Fixture;
        await DispatchAsync(run);
        await RunAllAsync(run);
        actors.Hold(2);
        var two = Deliver(run, 2);
        await actors.HeldAsync(2);

        // It merges cleanly, but the file it changes now holds a secret.
        await CommitAsync(run, "src/part1.js", Lines("const key = 'AKIAIOSFODNN7EXAMPLE';", "// g"));
        actors.Release(2);
        await two;

        var step = await StepAsync(run, 2);
        Assert.Equal((StepStatus.Rejected, 1, 0), (step.Status, step.Attempt, step.JoinFailures));
        Assert.Contains(step.Violations!, v => v.Severity == ViolationSeverity.Error);
        Assert.Equal([1], await CommittedAsync(run));
        Assert.Equal([2], await QueuedStepsAsync(run));
    }

    [Fact]
    public async Task FR637_A_failed_push_keeps_the_steps_completed_and_the_next_ones_start()
    {
        using var actors = new StepActors(Edits);
        var run = await ParallelRuns.StartAsync(factory, actors, [.. Independent(2), Step(3, [1, 2], "src/part3.js")], atOnce: 2, services: UnpublishedBranches.Use);
        using var _ = run.Fixture;
        await DispatchAsync(run);

        await RunAllAsync(run);

        Assert.Equal([StepStatus.Completed, StepStatus.Completed, StepStatus.Pending], (await StepsAsync(run)).Select(s => s.Status));
        Assert.Equal(2, (await LifecycleSeed.EventsAsync(run.App, run.Id, EventTypes.GitPushFailed)).Count);
        Assert.Equal([1, 2], (await CommittedAsync(run)).Order());
        Assert.Equal([3], await QueuedStepsAsync(run));
    }

    // ---------- the worker ----------

    [Fact]
    public async Task FR636_FR637_The_worker_runs_the_specs_example_to_the_end()
    {
        using var actors = new StepActors(ExampleEdits);
        var run = await StartAsync(actors, Example(), atOnce: 3);
        using var _ = run.Fixture;

        var worker = await WorkerAsync(run, concurrency: 3);

        var claimed = new List<int>();
        while (claimed.Count < 10 && (claimed.Count == 0 || claimed[^1] > 0))
        {
            claimed.Add(await worker.RunOnceAsync(Ct));
        }

        Assert.Equal([1, 1, 2, 1, 1, 0], claimed); // the job that names no step, 1, 2 with 3, 4, 5
        Assert.All(await StepsAsync(run), s => Assert.Equal((StepStatus.Completed, 1), (s.Status, s.Attempt)));
        Assert.Single(await LifecycleSeed.EventsAsync(run.App, run.Id, EventTypes.ExecutionCompleted));
        Assert.Equal((0, string.Empty), (await WorktreesAsync(run), await CheckpointsAsync(run)));
    }

    // ---------- helpers ----------

    private sealed class HostLostException : Exception;

    /// <summary>A worker for execution jobs. The database is shared, so the jobs other tests left queued are put off.</summary>
    private static async Task<JobWorker> WorkerAsync(Started run, int concurrency)
    {
        await ProjectApi.WithDbAsync(run.App, db => db.Jobs
            .Where(j => j.ProjectId != run.Id && j.Type == SdlcJobTypes.Execution && j.Status == JobStatus.Queued)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.RunAfter, DateTimeOffset.UtcNow.AddDays(1)), Ct));
        return new JobWorker(
            run.App.Services.GetRequiredService<IServiceScopeFactory>(),
            [.. run.App.Services.GetServices<JobHandlerRegistration>().Where(r => r.JobType == SdlcJobTypes.Execution)],
            Options.Create(new JobOptions { Enabled = true, Concurrency = concurrency }),
            TimeProvider.System,
            run.App.Services.GetRequiredService<ILogger<JobWorker>>());
    }

    private Task<Started> StartAsync(StepActors actors, PlanStep[] plan, int atOnce) => ParallelRuns.StartAsync(factory, actors, plan, atOnce);

    private static Task<JobStatus> JobStatusAsync(Started run, Guid jobId) =>
        ProjectApi.WithDbAsync(run.App, db => db.Jobs.Where(j => j.Id == jobId).Select(j => j.Status).SingleAsync(Ct));

    private static Task<int> SetJobAsync(Started run, Guid jobId, JobStatus status) =>
        ProjectApi.WithDbAsync(run.App, db => db.Jobs.Where(j => j.Id == jobId).ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, status), Ct));

    /// <summary>A dead letter of a step's own job, from when steps ran at once.</summary>
    private static Task<Job> AddDeadStepJobAsync(Started run, int number) =>
        ProjectApi.WithDbAsync(run.App, async db =>
        {
            var like = await db.Jobs.AsNoTracking().FirstAsync(j => j.ProjectId == run.Id && j.Type == SdlcJobTypes.Execution, Ct);
            var at = DateTimeOffset.UtcNow.AddMinutes(-5);
            var job = new Job
            {
                Type = like.Type,
                Payload = like.Payload,
                ProjectId = run.Id,
                StepId = run.Numbers.Single(n => n.Value == number).Key,
                Status = JobStatus.Dead,
                Attempts = 4,
                RunAfter = at,
                CreatedAt = at,
                CompletedAt = at,
            };
            db.Jobs.Add(job);
            await db.SaveChangesAsync(Ct);
            return job;
        });

    private static async Task RetryAsync(Started run, Job dead)
    {
        await using var scope = run.App.Services.CreateAsyncScope();
        Assert.True((await scope.ServiceProvider.GetRequiredService<DeadLetterService>().RetryAsync(dead.Id, Ct)).IsSuccess);
    }

    /// <summary>Whether nobody holds the project's row, asked without waiting.</summary>
    private static Task<bool> IsProjectFreeAsync(Started run) =>
        ProjectApi.WithDbAsync(run.App, async db =>
        {
            try
            {
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM projects WHERE id = {run.Id} FOR NO KEY UPDATE NOWAIT", Ct);
                return true;
            }
            catch (Npgsql.PostgresException ex) when (ex.SqlState == Npgsql.PostgresErrorCodes.LockNotAvailable)
            {
                return false;
            }
        });
}
