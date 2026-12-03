using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// D-0.9.0-13 (0.9.0): the <c>fixture-handler-output</c> pack (the engine tests' fixture): handler <c>tally</c> → handler
/// <c>report</c> → gate <c>approve</c> → handler <c>close</c>, its handlers answering what <see cref="HandlerOutputScript"/>
/// says and its veto reading the stored tally.
/// </summary>
public sealed class HandlerOutputFixturePack : IPipelinePack
{
    public const string PipelineId = "fixture-handler-output";
    public const string TallyHandler = "fixture-handler-output.tally";
    public const string ReportHandler = "fixture-handler-output.report";
    public const string CloseHandler = "fixture-handler-output.close";
    public const string TallyLimitGuard = "fixture-handler-output.tally-limit";

    public string Id => PipelineId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml", Read(PipelineId + ".pipeline.yaml"));
        registry.AddSchema("brief.schema.json", Read("brief.schema.json"));
        registry.AddSchema("tally.schema.json", Read("tally.schema.json"));
        registry.AddStageHandler(TallyHandler);
        registry.AddStageHandler(ReportHandler);
        registry.AddStageHandler(CloseHandler);
        registry.AddGuard(TallyLimitGuard);
    }

    private static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", name));
}

/// <summary>What each <c>fixture-handler-output</c> handler returns as its output, and the stage ids it ran on.</summary>
public sealed class HandlerOutputScript
{
    public string? Tally { get; set; } = """{ "count": 3 }""";

    public string? Report { get; set; } = "# Report\n\nThree items.";

    /// <summary>Returned by <c>close</c>, which declares no output: it must never be stored.</summary>
    public string? Close { get; set; } = "Not stored: close declares no output.";

    public System.Collections.Concurrent.ConcurrentQueue<string> Ran { get; } = new();

    /// <summary>The tally veto fails its first evaluation transiently (after the tally was stored), so the job is delivered
    /// again on the same stage execution.</summary>
    public bool FailVetoOnce { get; set; }
}

/// <summary>A <c>fixture-handler-output</c> handler answering its <see cref="HandlerOutputScript"/> entry.</summary>
public abstract class ScriptedHandler(HandlerOutputScript script, Func<HandlerOutputScript, string?> output) : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        script.Ran.Enqueue(context.StageId);
        return Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Completed) { Output = output(script) });
    }
}

public sealed class TallyHandler(HandlerOutputScript script) : ScriptedHandler(script, s => s.Tally);

public sealed class ReportHandler(HandlerOutputScript script) : ScriptedHandler(script, s => s.Report);

public sealed class CloseHandler(HandlerOutputScript script) : ScriptedHandler(script, s => s.Close);

/// <summary>The tally veto: it reads the run's stored <c>tally</c> (so the output must be stored before the veto runs) and
/// vetoes a count over <see cref="Max"/>, or a missing tally.</summary>
public sealed class TallyLimitGuard(Tevrin.Engine.Runtime.Persistence.IEngineDbContext db, HandlerOutputScript script) : IGuard
{
    public const int Max = 10;

    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (script.FailVetoOnce)
        {
            script.FailVetoOnce = false;
            throw new JobFailedException("The tally limit is unavailable.", transient: true);
        }

        var tally = await db.Artifacts.AsNoTracking()
            .Where(a => a.PipelineRunId == context.RunId && a.Type == "tally")
            .OrderByDescending(a => a.Version)
            .Select(a => a.Content)
            .FirstOrDefaultAsync(cancellationToken);
        if (tally is null)
        {
            return GuardResult.Fail("no tally stored");
        }

        using var doc = JsonDocument.Parse(tally);
        var count = doc.RootElement.GetProperty("count").GetInt32();
        return count > Max ? GuardResult.Fail($"count {count} is over {Max}") : GuardResult.Pass;
    }
}

/// <summary>
/// D-0.9.0-13 (0.9.0): a top-level handler stage that declares an output and returns <see cref="StageHandlerResult.Output"/>
/// has it stored as a new version of that artifact, through the agent outputs' path: the schema check, auto_lock or a draft
/// for its gate, the content hash, and saved before the stage's veto reads it. A handler with no <c>output</c> still has
/// what it returns ignored.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HandlerOutputTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> App(TevrinApiFactory api, HandlerOutputScript script, TimeProvider? clock = null) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            if (clock is not null)
            {
                s.AddSingleton(clock);
            }

            s.AddPipelinePack(new HandlerOutputFixturePack());
            s.AddSingleton(script);
            s.AddPipelineStageHandler<TallyHandler>(HandlerOutputFixturePack.TallyHandler);
            s.AddPipelineStageHandler<ReportHandler>(HandlerOutputFixturePack.ReportHandler);
            s.AddPipelineStageHandler<CloseHandler>(HandlerOutputFixturePack.CloseHandler);
            s.AddPipelineGuard<TallyLimitGuard>(HandlerOutputFixturePack.TallyLimitGuard);
        }));

    private static async Task<Guid> StartAsync(WebApplicationFactory<Program> app, ProjectFixture fixture)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = HandlerOutputFixturePack.PipelineId, approvalMode = "advisory", inputs = new { brief = new { topic = "Tides" } } },
                Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return run.Id;
    }

    /// <summary>The run as the API shows it: <c>waiting_on_gate</c> is derived on read (§4.57), never stored.</summary>
    private static async Task<PipelineRunDto> ShownAsync(ProjectFixture fixture, Guid runId) =>
        await ProjectApi.ReadAsync<PipelineRunDto>(await fixture.Owner.Client.GetAsync($"/api/pipeline-runs/{runId}", Ct));

    private static Task<PipelineRun> RunAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    private static Task<List<Artifact>> ArtifactsAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking().Where(a => a.PipelineRunId == runId).OrderBy(a => a.CreatedAt).ToListAsync(Ct));

    [Fact]
    public async Task D_0_9_0_13_handler_outputs_are_stored_locked_or_draft_with_their_hash_and_the_gate_approves_the_draft()
    {
        var script = new HandlerOutputScript();
        await using var app = App(factory, script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, HandlerOutputFixturePack.PipelineId);
        var runId = await StartAsync(app, fixture);

        // tally (auto_lock) is locked at once; report (approval required) is the draft the gate waits on.
        var waiting = await ShownAsync(fixture, runId);
        Assert.Equal((GenericRunStatus.WaitingOnGate, "approve"), (waiting.Status, waiting.CurrentStage));
        var stored = await ArtifactsAsync(app, runId);
        var tally = Assert.Single(stored, a => a.Type == "tally");
        Assert.Equal((script.Tally, ArtifactStatus.Locked, ContentHash.Compute(script.Tally!), (Guid?)null), (tally.Content, tally.Status, tally.ContentHash, tally.AgentRunId));
        Assert.NotNull(tally.ApprovedAt);
        var report = Assert.Single(stored, a => a.Type == "report");
        Assert.Equal((script.Report, ArtifactStatus.Draft), (report.Content, report.Status));
        Assert.Equal(ContentHash.Compute(script.Report!), report.ContentHash);

        // The host's hooks announced each version (the same audit event as an agent output's).
        var created = await ProjectApi.WithDbAsync(app, db => db.Events.AsNoTracking()
            .CountAsync(e => e.ProjectId == fixture.Project.Id && e.Type == EventTypes.ArtifactCreated, Ct));
        Assert.True(created >= 2, $"{created} artifact.created events");

        var gate = Assert.Single(await ProjectApi.WithDbAsync(app, db => db.ApprovalGates.AsNoTracking().Where(g => g.PipelineRunId == runId).ToListAsync(Ct)));
        await ProjectApi.ReadAsync<PipelineGateDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/gates/{gate.Id}/approve", new { comment = "Fine" }, Ct));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        // close ran, its returned text wasn't stored (it declares no output), and the run completed.
        Assert.Equal(["tally", "report", "close"], script.Ran);
        Assert.Equal(GenericRunStatus.Completed, (await RunAsync(app, runId)).Status);
        var after = await ArtifactsAsync(app, runId);
        Assert.Equal(ArtifactStatus.Locked, Assert.Single(after, a => a.Type == "report").Status);
        Assert.DoesNotContain(after, a => a.Content == script.Close);
        Assert.Equal(["brief", "tally", "report"], after.Select(a => a.Type));
    }

    [Fact]
    public async Task D_0_9_0_13_the_stage_veto_reads_the_stored_output()
    {
        var script = new HandlerOutputScript { Tally = """{ "count": 12 }""" };
        await using var app = App(factory, script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, HandlerOutputFixturePack.PipelineId);
        var runId = await StartAsync(app, fixture);

        var run = await RunAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, "vetoed"), (run.Status, run.Outcome));
        Assert.Equal(["tally"], script.Ran);
        var execution = await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking().SingleAsync(e => e.PipelineRunId == runId && e.StageId == "tally", Ct));
        Assert.Contains($"{HandlerOutputFixturePack.TallyLimitGuard}: count 12 is over {TallyLimitGuard.Max}", execution.VetoFindings, StringComparison.Ordinal);
    }

    [Fact]
    public async Task D_0_9_0_13_an_output_outside_its_schema_fails_the_stage_with_VALIDATION_and_stores_nothing()
    {
        var script = new HandlerOutputScript { Tally = """{ "count": "three" }""" };
        await using var app = App(factory, script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, HandlerOutputFixturePack.PipelineId);
        var runId = await StartAsync(app, fixture);

        var failed = Assert.Single(await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Type == EngineJobTypes.StageRun && j.Status == JobStatus.Failed)
            .ToListAsync(Ct)));
        Assert.StartsWith(ErrorCodes.Validation + ":", failed.LastError, StringComparison.Ordinal);
        Assert.Contains("tally.schema.json", failed.LastError, StringComparison.Ordinal);
        Assert.Equal(["brief"], (await ArtifactsAsync(app, runId)).Select(a => a.Type));
        Assert.Equal("tally", (await RunAsync(app, runId)).CurrentStage);
    }

    [Fact]
    public async Task D_0_9_0_13_a_redelivery_of_the_same_stage_execution_stores_one_version()
    {
        var script = new HandlerOutputScript { FailVetoOnce = true };
        await using var app = App(factory, script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, HandlerOutputFixturePack.PipelineId);
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = HandlerOutputFixturePack.PipelineId, approvalMode = "advisory", inputs = new { brief = new { topic = "Tides" } } },
                Ct),
            HttpStatusCode.Created);

        // The first delivery stored the tally, then its veto failed transiently: the job is dead-lettered on that entry.
        var job = Assert.Single(await FixtureLinearApp.QueuedDriverJobsAsync(app, fixture.Project.Id));
        await AgentJobs.RunCoreAsync(app, job);
        Assert.Single(await ArtifactsAsync(app, run.Id), a => a.Type == "tally");
        Assert.Equal("tally", (await RunAsync(app, run.Id)).CurrentStage);

        // Delivered again on the same execution: the handler runs again but no second version is stored.
        await AgentJobs.RunCoreAsync(app, job);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Equal(["tally", "tally", "report"], script.Ran);
        var tally = Assert.Single(await ArtifactsAsync(app, run.Id), a => a.Type == "tally");
        var execution = await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking().SingleAsync(e => e.PipelineRunId == run.Id && e.StageId == "tally", Ct));
        Assert.Equal(EngineRunDriver.OutputVersionId(execution.Id, "tally"), tally.Id);
        Assert.Equal("approve", (await RunAsync(app, run.Id)).CurrentStage);
    }

    [Fact]
    public async Task D_0_9_0_13_a_re_entry_under_a_frozen_clock_stores_a_new_version()
    {
        // A clock that never moves: the re-entered execution starts at the same instant the first report was stored.
        var script = new HandlerOutputScript();
        await using var app = App(factory, script, new TriggerClock(new DateTimeOffset(2030, 12, 2, 9, 0, 0, TimeSpan.Zero)));
        using var fixture = await ProjectApi.EngineFixtureAsync(app, HandlerOutputFixturePack.PipelineId);
        var runId = await StartAsync(app, fixture);

        var gate = Assert.Single(await ProjectApi.WithDbAsync(app, db => db.ApprovalGates.AsNoTracking().Where(g => g.PipelineRunId == runId).ToListAsync(Ct)));
        script.Report = "# Report\n\nThree items, re-checked.";
        await ProjectApi.ReadAsync<PipelineGateDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/gates/{gate.Id}/reject", new { comment = "Re-check it" }, Ct));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        // on_reject re-entered report: its handler's new output is stored (the earlier draft superseded), and the gate waits again.
        Assert.Equal(["tally", "report", "report"], script.Ran);
        var reports = (await ArtifactsAsync(app, runId)).Where(a => a.Type == "report").OrderBy(a => a.Version).ToList();
        Assert.Equal(2, reports.Count);
        Assert.Equal(reports[0].CreatedAt, reports[1].CreatedAt);
        Assert.Equal((ArtifactStatus.Superseded, ArtifactStatus.Draft), (reports[0].Status, reports[1].Status));
        Assert.Equal(script.Report, reports[1].Content);
        Assert.Equal(GenericRunStatus.WaitingOnGate, (await ShownAsync(fixture, runId)).Status);
    }
}
