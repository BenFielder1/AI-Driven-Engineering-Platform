using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Artifacts;
using static Tevrin.IntegrationTests.Support.StepConversations;

namespace Tevrin.IntegrationTests.Support;

/// <summary>Projects whose steps run at once (FR-636, FR-637): start one, deliver its jobs, read its steps and branch.</summary>
internal static class ParallelRuns
{
    private const string App = "src/App.tsx";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public sealed record Started(WebApplicationFactory<Program> App, ProjectFixture Fixture, IReadOnlyDictionary<Guid, int> Numbers)
    {
        public Guid Id => Fixture.Project.Id;

        public int? Number(Job job) => job.StepId is { } id ? Numbers[id] : null;
    }

    public static PlanStep Step(int number, int[] dependencies, string path, FileAction action = FileAction.Create) =>
        new(number, $"Part {number}", StepActors.Task(number), [new DeclaredFile(path, action)], dependencies);

    public static PlanStep[] Independent(int count) => [.. Enumerable.Range(1, count).Select(n => Step(n, [], $"src/part{n}.js"))];

    /// <summary>§4.137's example: 3 and 4 both change App.tsx.</summary>
    public static PlanStep[] Example() =>
    [
        Step(1, [], App),
        Step(2, [1], "src/part2.js"),
        Step(3, [1], App, FileAction.Modify),
        Step(4, [1], App, FileAction.Modify),
        Step(5, [2, 3, 4], "src/part5.js"),
    ];

    /// <summary>Each step writes its number and run into its file.</summary>
    public static FakeToolCall[] ExampleEdits(int step, int run) => [Write(step is 2 or 5 ? $"src/part{step}.js" : App, $"// {step}.{run}\n")];

    public static FakeToolCall[] Edits(int step, int run) => [Write($"src/part{step}.js", $"// {step}.{run}\n")];

    /// <summary>A project in execution with <paramref name="plan"/> locked, started: the job that names no step is queued.</summary>
    public static async Task<Started> StartAsync(
        TevrinApiFactory factory, StepActors actors, PlanStep[] plan, int atOnce, bool planFields = true, Action<IServiceCollection>? services = null)
    {
        var app = WithConversation(factory, actors).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ILlmProvider>();
            s.AddTransient(sp => actors.Observe(sp.GetRequiredService<FakeLlmProvider>()));
            services?.Invoke(s);
        }));

        // The requests go to the host that runs the steps, so an approval, a rollback or a deletion finds them there and stops them.
        var fixture = await ProjectApi.FixtureAsync(app);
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

    public static async Task SetAtOnceAsync(Started run, int atOnce) =>
        await ProjectApi.ReadAsync<ProjectDto>(await ProjectApi.PatchAsync(run.Fixture.Owner.Client, run.Fixture.Path, new { maxParallelSteps = atOnce }));

    public static async Task PostAsync(Started run, string action) =>
        await ProjectApi.ReadAsync<ExecutionStateDto>(
            await run.Fixture.Contributor.Client.PostAsJsonAsync($"{run.Fixture.Path}/execution/{action}", new { }, Ct), HttpStatusCode.Accepted);

    public static async Task<List<Job>> QueuedAsync(Started run) =>
        [.. (await LifecycleSeed.JobsAsync(run.App, run.Id)).Where(j => j.Type == SdlcJobTypes.Execution && j.Status == JobStatus.Queued)];

    /// <summary>The numbers of the steps with a queued job, and that no other execution job is queued.</summary>
    public static async Task<List<int>> QueuedStepsAsync(Started run) => [.. (await QueuedAsync(run)).Select(j => run.Number(j)!.Value).Order()];

    /// <summary>Delivers the job that names no step; the steps that have a queued job afterwards.</summary>
    public static async Task<List<int>> DispatchAsync(Started run)
    {
        await AgentJobs.RunAsync(run.App, (await QueuedAsync(run)).Single(j => j.StepId is null));
        return await QueuedStepsAsync(run);
    }

    /// <summary>Delivers the queued job of a step on another thread, as the worker does.</summary>
    public static async Task Deliver(Started run, int number)
    {
        var job = (await QueuedAsync(run)).Single(j => run.Number(j) == number);
        await Task.Run(() => AgentJobs.RunAsync(run.App, job), Ct);
    }

    /// <summary>Delivers every execution job that is queued now, at once.</summary>
    public static async Task RunAllAsync(Started run) =>
        await Task.WhenAll((await QueuedAsync(run)).Select(job => Task.Run(() => AgentJobs.RunAsync(run.App, job), Ct)));

    /// <summary>Puts a failed job back as the worker does for a retry, with the error its handler gave.</summary>
    public static Task<int> RequeueAsync(Started run, Job job, DateTimeOffset runAfter) =>
        ProjectApi.WithDbAsync(run.App, db => db.Jobs.Where(j => j.Id == job.Id).ExecuteUpdateAsync(
            s => s.SetProperty(j => j.Status, JobStatus.Queued).SetProperty(j => j.RunAfter, runAfter).SetProperty(j => j.CompletedAt, (DateTimeOffset?)null), Ct));

    /// <summary>Like the worker after a dead letter: its ended hooks.</summary>
    public static async Task EndAsync(Started run, Job job)
    {
        await using var scope = run.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        foreach (var hook in scope.ServiceProvider.GetServices<IJobEndedHook>())
        {
            await hook.OnJobEndedAsync(db, new JobEnded(job.Id, job.Type, run.Id, DeadLettered: true, ErrorCodes.ProviderError, job.StepId), Ct);
        }

        await db.SaveChangesAsync(Ct);
    }

    public static Task<List<ExecutionStep>> StepsAsync(Started run) =>
        ProjectApi.WithDbAsync(run.App, db => db.ExecutionSteps.AsNoTracking().Where(s => s.ProjectId == run.Id).OrderBy(s => s.StepNumber).ToListAsync(Ct));

    public static async Task<ExecutionStep> StepAsync(Started run, int number) => (await StepsAsync(run)).Single(s => s.StepNumber == number);

    public static async Task<ExecutionStepsDto> StepsDtoAsync(Started run) =>
        await ProjectApi.ReadAsync<ExecutionStepsDto>(await run.Fixture.Viewer.Client.GetAsync(new Uri($"{run.Fixture.Path}/execution/steps", UriKind.Relative), Ct));

    public static Task<string> BranchAsync(Started run) =>
        ProjectApi.WithDbAsync(run.App, db => db.ReleaseVersions.AsNoTracking().Where(v => v.ProjectId == run.Id && v.BranchName != null).Select(v => v.BranchName!).SingleAsync(Ct));

    public static async Task<string> GitAsync(Started run, params string[] arguments)
    {
        var root = run.App.Services.GetRequiredService<IWorkingCopies>().PathFor(run.Id);
        var result = await run.App.Services.GetRequiredService<IGitCli>().RunAsync(root, arguments, Ct);
        Assert.True(result.Succeeded, result.StandardError);
        return result.StandardOutput;
    }

    /// <summary>The numbers of the steps with a commit on the branch, oldest first, by their trailers.</summary>
    public static async Task<List<int>> CommittedAsync(Started run)
    {
        var log = await GitAsync(run, "log", "--reverse", "--format=%B", await BranchAsync(run), "--");
        return [.. log.Split('\n').SelectMany(line => run.Numbers.Where(n => line.Trim() == CodeGeneration.StepTrailerLine(n.Key)).Select(n => n.Value))];
    }

    public static async Task CommitAsync(Started run, string path, string content)
    {
        var id = Guid.CreateVersion7();
        await run.App.Services.GetRequiredService<IWorkingCopies>().CommitStepAsync(
            run.Id, await BranchAsync(run), id, [new ProducedFile(path, content)], CodeGeneration.CommitMessage(0, "Elsewhere", [path], id), Ct);
    }

    public static async Task<string?> ReadAsync(Started run, string path)
    {
        var copies = run.App.Services.GetRequiredService<IWorkingCopies>();
        var head = await copies.ResolveCommitAsync(run.Id, $"refs/heads/{await BranchAsync(run)}", Ct);
        return (await copies.ReadTextAtCommitAsync(run.Id, head!, [path], 1_000_000, Ct)).GetValueOrDefault(path);
    }

    /// <summary>The transitions up to execution, so the project can be rolled back.</summary>
    public static async Task AddHistoryAsync(Started run)
    {
        (Phase From, Phase To)[] history = [(Phase.Refinement, Phase.Specification), (Phase.Specification, Phase.Planning), (Phase.Planning, Phase.Execution)];
        for (var i = 0; i < history.Length; i++)
        {
            await LifecycleSeed.AddTransitionAsync(run.App, run.Id, history[i].From, history[i].To, i + 2, DateTimeOffset.UtcNow.AddHours(-1).AddMinutes(i));
        }
    }

    /// <summary>Lets held first runs of <paramref name="steps"/> go once each has been told to stop.</summary>
    public static async Task ReleaseStoppedAsync(StepActors actors, params int[] steps)
    {
        await Task.WhenAll(steps.Select(s => actors.StoppedAsync(s)));
        foreach (var step in steps)
        {
            actors.Release(step);
        }
    }

    /// <summary>A draft of a new plan with <paramref name="count"/> steps.</summary>
    public static Task<Artifact> AddPlanDraftAsync(Started run, int count)
    {
        PlanStep[] plan = [.. Enumerable.Range(1, count).Select(n => Step(n, [], $"src/new{n}.js") with { Covers = ["FR-1"], Sections = [], Read = [], Shared = [] })];
        return LifecycleSeed.AddArtifactAsync(
            run.App, run.Id, SdlcArtifacts.ImplementationPlan, ArtifactStatus.Draft, version: 2, projectVersionAtCreation: 4, content: PlanDocument.Render(SdlcArtifacts.ImplementationPlan, plan));
    }

    /// <summary>
    /// Approves a new plan with <paramref name="count"/> steps; <paramref name="meanwhile"/> lets running steps go, which the
    /// approval waits for. The run knows the new steps afterwards.
    /// </summary>
    public static async Task<Started> ReplacePlanAsync(Started run, int count, Func<Task>? meanwhile = null)
    {
        var draft = await AddPlanDraftAsync(run, count);
        var approval = ArtifactApi.DecideAsync(run.Fixture.Owner.Client, run.Id, draft.Id, "approve");
        await (meanwhile?.Invoke() ?? Task.CompletedTask);
        await ArtifactApi.ReadAsync(await approval);
        var steps = await ProjectApi.WithDbAsync(run.App, db => db.ExecutionSteps.AsNoTracking().Where(s => s.PlanArtifactId == draft.Id).ToListAsync(Ct));
        return run with { Numbers = steps.ToDictionary(s => s.Id, s => s.StepNumber) };
    }

    /// <summary>The worktrees of the project's repository, without its own.</summary>
    public static async Task<int> WorktreesAsync(Started run) =>
        (await GitAsync(run, "worktree", "list", "--porcelain")).Split('\n').Count(l => l.StartsWith("worktree ", StringComparison.Ordinal)) - 1;

    /// <summary>The steps' checkpoint refs.</summary>
    public static async Task<string> CheckpointsAsync(Started run) => (await GitAsync(run, "for-each-ref", "refs/tevrin/steps")).Trim();
}
