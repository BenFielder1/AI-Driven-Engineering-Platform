using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-394 (0.9.0, M78): the <c>recheck</c> test pack: handler <c>forecast</c>, then the handler follow-up <c>check</c>
/// every day for 3 days (the engine tests' <c>fixture-recheck</c>, with this pack's handler names). The check answers what
/// <see cref="RecheckScript"/> says and records the follow-up fact it got.
/// </summary>
public sealed class RecheckFixturePack : IPipelinePack
{
    public const string PipelineId = "fixture-recheck";
    public const string ForecastHandler = "recheck.forecast";
    public const string CheckHandler = "recheck.check";

    public const string Yaml = """
        pipeline: fixture-recheck
        version: 1
        title: Fixture recheck
        trigger: { kind: manual }
        approval_modes: [strict, advisory, autonomous]
        default_approval_mode: advisory
        start: [forecast]

        artifacts:
          question:   { title: Question, format: markdown, approval: auto_lock, cascade: none, input: true }
          forecast:   { title: Forecast, format: json, approval: auto_lock, cascade: none }
          resolution: { title: Resolution, format: json, approval: auto_lock, cascade: none }

        statuses:
          forecasting: { generic: active }
          checking:    { generic: active }

        stages:
          - id: forecast
            title: Forecast
            status: forecasting
            handler: recheck.forecast
            inputs: [question]
            output: forecast
            requires:
              - { input: question }

          - id: check
            title: Check the resolution
            status: checking
            handler: recheck.check
            inputs: [forecast]
            output: resolution

        followups:
          - { stage: check, every: 1d, for: 3d }
        """;

    /// <summary>FR-394: the same pipeline with a one-off handler follow-up a day after completion.</summary>
    public const string OneOffPipelineId = "fixture-recheck-once";

    public static string OneOffYaml => Yaml
        .Replace("pipeline: fixture-recheck\n", "pipeline: fixture-recheck-once\n", StringComparison.Ordinal)
        .Replace("every: 1d, for: 3d", "after: [1d]", StringComparison.Ordinal);

    public string Id => "recheck";

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml", Yaml);
        registry.AddDefinition(OneOffPipelineId + ".pipeline.yaml", OneOffYaml);
        registry.AddStageHandler(ForecastHandler);
        registry.AddStageHandler(CheckHandler);
    }
}

/// <summary>FR-394: what each check answers (in order; <c>Waiting</c> once they run out) and the facts the checks got.</summary>
public sealed class RecheckScript
{
    public const string Failure = "The resolution source is down.";

    public ConcurrentQueue<StageHandlerOutcome> Answers { get; } = new();

    public ConcurrentQueue<FollowUpFact> Checks { get; } = new();

    /// <summary>When set, every check throws it instead of answering.</summary>
    public Exception? Throw { get; set; }
}

public sealed class RecheckForecastHandler : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken) =>
        Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Completed) { Output = """{ "p": 0.6 }""" });
}

public sealed class RecheckCheckHandler(RecheckScript script) : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        script.Checks.Enqueue(context.Facts.Get<FollowUpFact>()!);
        if (script.Throw is { } error)
        {
            throw error;
        }

        var outcome = script.Answers.TryDequeue(out var answer) ? answer : StageHandlerOutcome.Waiting;
        return Task.FromResult(new StageHandlerResult(outcome, outcome == StageHandlerOutcome.Failed ? RecheckScript.Failure : null)
        {
            Output = outcome == StageHandlerOutcome.Completed ? """{ "resolved": "yes" }""" : null,
        });
    }
}

/// <summary>
/// FR-394, §4.88 (0.9.0, M78): repeating handler follow-ups end to end. Completing the run queues check 1 a day later;
/// each check queues the next at <c>completed_at + n × every</c> until one completes, three fail in a row
/// (<c>followup_failed</c>) or the last one passes (<c>followup_expired</c>); cancelling the completed run cancels the
/// pending check.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class RepeatingFollowUpTests(TevrinApiFactory factory)
{
    private static readonly DateTimeOffset T0 = new(2030, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> App(TevrinApiFactory api, RecheckScript script, TriggerClock clock) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(clock);
            s.AddPipelinePack(new RecheckFixturePack());
            s.AddSingleton(script);
            s.AddPipelineStageHandler<RecheckForecastHandler>(RecheckFixturePack.ForecastHandler);
            s.AddPipelineStageHandler<RecheckCheckHandler>(RecheckFixturePack.CheckHandler);
        }));

    private static async Task<Guid> CompletedRunAsync(
        WebApplicationFactory<Program> app, ProjectFixture fixture, string pipelineId = RecheckFixturePack.PipelineId)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId, approvalMode = "advisory", inputs = new { question = "Will it rain on Friday?" } },
                Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        var done = await RunRowAsync(app, run.Id);
        Assert.Equal((GenericRunStatus.Completed, (DateTimeOffset?)T0), (done.Status, done.CompletedAt));
        return run.Id;
    }

    private static Task<PipelineRun> RunRowAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    private static Task<List<StageExecution>> ChecksAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == "check").OrderBy(e => e.EnteredAt).ThenBy(e => e.Id).ToListAsync(Ct));

    private static Task<Job> JobAsync(WebApplicationFactory<Program> app, Guid jobId) =>
        ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == jobId, Ct));

    private static string? LabelOf(Job job) => StageRunPayload.Parse(job.Payload)?.FollowUp;

    /// <summary>Runs the one queued check at its due time; returns its job.</summary>
    private static async Task<Job> RunDueCheckAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, TriggerClock clock, int day)
    {
        var due = Assert.Single(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal(($"followup:1d#{day}", T0.AddDays(day)), (LabelOf(due), due.RunAfter));
        clock.Set(T0.AddDays(day));
        await AgentJobs.RunAsync(app, due);
        return due;
    }

    [Fact]
    public async Task FR394_waiting_twice_then_completed_runs_on_days_1_2_and_3_and_queues_nothing_after()
    {
        var script = new RecheckScript();
        foreach (var answer in new[] { StageHandlerOutcome.Waiting, StageHandlerOutcome.Waiting, StageHandlerOutcome.Completed })
        {
            script.Answers.Enqueue(answer);
        }

        var clock = new TriggerClock(T0);
        await using var app = App(factory, script, clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var runId = await CompletedRunAsync(app, fixture);

        for (var day = 1; day <= 3; day++)
        {
            var job = await RunDueCheckAsync(app, fixture, clock, day);
            Assert.Equal(JobStatus.Succeeded, (await JobAsync(app, job.Id)).Status);
        }

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal(
            [new FollowUpFact("followup:1d#1", 1, T0), new FollowUpFact("followup:1d#2", 2, T0), new FollowUpFact("followup:1d#3", 3, T0)],
            script.Checks);
        var checks = await ChecksAsync(app, runId);
        Assert.Equal(
            [("followup:1d#1", "waiting"), ("followup:1d#2", "waiting"), ("followup:1d#3", "completed")],
            checks.Select(e => (e.FollowUp!, e.Outcome!)));
        Assert.Equal([T0.AddDays(1), T0.AddDays(2), T0.AddDays(3)], checks.Select(e => e.EnteredAt));

        // The completing check's output is stored with its label; the run stays completed.
        var resolution = await ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking()
            .SingleAsync(a => a.PipelineRunId == runId && a.Type == "resolution", Ct));
        Assert.Equal(("followup:1d#3", ArtifactStatus.Locked), (resolution.Variant, resolution.Status));
        Assert.Equal(GenericRunStatus.Completed, (await RunRowAsync(app, runId)).Status);
    }

    [Fact]
    public async Task FR394_always_waiting_makes_the_third_check_the_last_and_it_records_followup_expired()
    {
        var script = new RecheckScript();
        var clock = new TriggerClock(T0);
        await using var app = App(factory, script, clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var runId = await CompletedRunAsync(app, fixture);

        for (var day = 1; day <= 3; day++)
        {
            await RunDueCheckAsync(app, fixture, clock, day);
        }

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal(["waiting", "waiting", "followup_expired"], (await ChecksAsync(app, runId)).Select(e => e.Outcome));
        Assert.False(await ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking().AnyAsync(a => a.PipelineRunId == runId && a.Type == "resolution", Ct)));
    }

    [Fact]
    public async Task FR394_a_failed_check_keeps_the_next_due_and_three_in_a_row_stop_with_followup_failed()
    {
        var script = new RecheckScript();
        foreach (var answer in new[] { StageHandlerOutcome.Failed, StageHandlerOutcome.Failed, StageHandlerOutcome.Failed })
        {
            script.Answers.Enqueue(answer);
        }

        var clock = new TriggerClock(T0);
        await using var app = App(factory, script, clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var runId = await CompletedRunAsync(app, fixture);

        for (var day = 1; day <= 3; day++)
        {
            // Each failed check fails its own job with the handler's error; the next check was queued first.
            var job = await JobAsync(app, (await RunDueCheckAsync(app, fixture, clock, day)).Id);
            Assert.Equal(JobStatus.Failed, job.Status);
            Assert.Contains(RecheckScript.Failure, job.LastError, StringComparison.Ordinal);
        }

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal(["failed", "failed", "followup_failed"], (await ChecksAsync(app, runId)).Select(e => e.Outcome));
        Assert.Equal(GenericRunStatus.Completed, (await RunRowAsync(app, runId)).Status);
    }

    [Fact]
    public async Task FR394_cancelling_the_completed_run_cancels_the_pending_check()
    {
        var script = new RecheckScript();
        var clock = new TriggerClock(T0);
        await using var app = App(factory, script, clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var runId = await CompletedRunAsync(app, fixture);
        await RunDueCheckAsync(app, fixture, clock, 1);
        var pending = Assert.Single(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal("followup:1d#2", LabelOf(pending));

        var cancelled = await ProjectApi.ReadAsync<PipelineRunDto>(await fixture.Owner.Client.PostAsync($"/api/pipeline-runs/{runId}/cancel", null, Ct));

        Assert.Equal(GenericRunStatus.Completed, cancelled.Status);
        Assert.Equal(JobStatus.Cancelled, (await JobAsync(app, pending.Id)).Status);
        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal(["waiting"], (await ChecksAsync(app, runId)).Select(e => e.Outcome));
    }

    public static TheoryData<string> Throwing => ["http", "transient"];

    [Theory]
    [MemberData(nameof(Throwing))]
    public async Task FR394_a_check_that_throws_is_failed_the_next_is_queued_and_three_in_a_row_end_with_followup_failed(string kind)
    {
        var script = new RecheckScript
        {
            Throw = kind == "http"
                ? new HttpRequestException(RecheckScript.Failure)
                : new JobFailedException(RecheckScript.Failure, transient: true),
        };
        var clock = new TriggerClock(T0);
        await using var app = App(factory, script, clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var runId = await CompletedRunAsync(app, fixture);

        for (var day = 1; day <= 3; day++)
        {
            // The worker doesn't retry the check: its job fails once, and the next check was queued first.
            var job = await JobAsync(app, (await RunDueCheckAsync(app, fixture, clock, day)).Id);
            Assert.Equal((JobStatus.Failed, 1), (job.Status, job.Attempts));
            Assert.Contains(RecheckScript.Failure, job.LastError, StringComparison.Ordinal);
        }

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        var checks = await ChecksAsync(app, runId);
        Assert.Equal(["failed", "failed", "followup_failed"], checks.Select(e => e.Outcome));
        Assert.All(checks, e => Assert.NotNull(e.ExitedAt));
    }

    [Fact]
    public async Task FR394_a_check_running_when_the_completed_run_is_cancelled_queues_no_next_check()
    {
        var script = new RecheckScript();
        var clock = new TriggerClock(T0);
        await using var app = App(factory, script, clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var runId = await CompletedRunAsync(app, fixture);
        var due = Assert.Single(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));

        // The check is running (claimed) when the owner cancels; then it finishes waiting.
        await ProjectApi.WithDbAsync(app, db => db.Jobs.Where(j => j.Id == due.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(j => j.Status, JobStatus.Running), Ct));
        await ProjectApi.ReadAsync<PipelineRunDto>(await fixture.Owner.Client.PostAsync($"/api/pipeline-runs/{runId}/cancel", null, Ct));
        Assert.Equal(JobStatus.Cancelled, (await JobAsync(app, due.Id)).Status);
        clock.Set(T0.AddDays(1));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var driver = scope.ServiceProvider.GetRequiredService<EngineRunDriver>();
            await driver.DriveAsync(new JobExecution(due.Id, due.Type, due.Payload, due.ProjectId, 1), Ct);
        }

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal(["cancelled"], (await ChecksAsync(app, runId)).Select(e => e.Outcome));
    }

    [Fact]
    public async Task FR394_a_one_off_handler_followup_that_waits_records_followup_expired()
    {
        var clock = new TriggerClock(T0);
        await using var app = App(factory, new RecheckScript(), clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var runId = await CompletedRunAsync(app, fixture, RecheckFixturePack.OneOffPipelineId);
        var due = Assert.Single(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Equal(("followup:1d", T0.AddDays(1)), (LabelOf(due), due.RunAfter));

        clock.Set(T0.AddDays(1));
        await AgentJobs.RunAsync(app, due);

        Assert.Equal(JobStatus.Succeeded, (await JobAsync(app, due.Id)).Status);
        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        var check = Assert.Single(await ChecksAsync(app, runId));
        Assert.Equal(("followup:1d", "followup_expired"), (check.FollowUp, check.Outcome));
    }

    [Fact]
    public async Task FR394_the_definition_dto_shows_every_and_for()
    {
        var clock = new TriggerClock(T0);
        await using var app = App(factory, new RecheckScript(), clock);
        using var fixture = await ProjectApi.FixtureAsync(app);
        var run = await RunRowAsync(app, await CompletedRunAsync(app, fixture));

        var definition = await ProjectApi.ReadAsync<PipelineDefinitionDto>(
            await fixture.Viewer.Client.GetAsync($"/api/pipelines/{RecheckFixturePack.PipelineId}/definitions/{run.DefinitionHash}", Ct));

        var followUp = Assert.Single(definition.FollowUps);
        Assert.Equal(("check", "1d", "3d"), (followUp.Stage, followUp.Every, followUp.For));
        Assert.Empty(followUp.After);
    }
}
