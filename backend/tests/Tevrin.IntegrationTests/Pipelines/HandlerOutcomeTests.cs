using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-395, FR-396 (0.9.0, M78): the <c>scored</c> test pack, <c>fixture-scored</c> (the engine tests' fixture): three
/// forecasters fan out, then the handler <c>scored.resolve</c> returns what <see cref="ResolveScript"/> says and records
/// the <see cref="OutcomesFact"/> it got.
/// </summary>
public sealed class ScoredFixturePack : IPipelinePack
{
    public const string PipelineId = "fixture-scored";
    public const string ResolveHandler = "scored.resolve";

    public static readonly string[] Forecasters = ["forecaster-base-rate", "forecaster-trend", "forecaster-contrarian"];

    public string Id => "scored";

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", PipelineId + ".pipeline.yaml")));
        static string Prompt(string name) => $"---\nversion: {name}-1\n---\nYou are a forecaster.\n<!-- user -->\nForecast: {{{{QUESTION}}}}\n";
        registry.AddPrompt("scored.forecast", Prompt("scored.forecast"));
        foreach (var forecaster in Forecasters)
        {
            // forecaster-base-rate → scored.forecast-base-rate (its prompt and job type).
            var name = "scored.forecast-" + forecaster["forecaster-".Length..];
            registry.AddPrompt(name, Prompt(name));
            registry.AddJobType(name);
        }

        registry.AddStageHandler(ResolveHandler);
    }
}

/// <summary>FR-395: what <c>scored.resolve</c> returns, and the outcomes facts it got.</summary>
public sealed class ResolveScript
{
    public IReadOnlyList<OutcomeObservation> Outcomes { get; set; } = [];

    public ConcurrentQueue<OutcomesFact?> Facts { get; } = new();
}

public sealed class ScoredResolveHandler(ResolveScript script) : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        script.Facts.Enqueue(context.Facts.Get<OutcomesFact>());
        return Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Completed)
        {
            Output = """{ "resolved": "yes" }""",
            Outcomes = script.Outcomes,
        });
    }
}

/// <summary>
/// FR-395, FR-396, §4.86 (0.9.0, M78): outcomes recorded by a handler, on a fan-out target. <c>hit = 1</c> on forecasts
/// 0.6, 0.8 and 0.3 stores 0.16, 0.04 and 0.49, each with its agent key as <c>branch</c> and source <c>stage:resolve</c>;
/// <c>settled</c> (whose prediction the handler's own output lacks) is skipped and noted on the execution; an undeclared
/// metric fails the stage; a user's record of the fan-out metric supersedes every branch; the M78 index allows one current
/// score per branch; and the prompt comparison means each forecaster's own score.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HandlerOutcomeTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly double[] Predictions = [0.6, 0.8, 0.3];

    private static WebApplicationFactory<Program> App(TevrinApiFactory api, ResolveScript script)
    {
        var forecasters = ScoredFixturePack.Forecasters
            .Select((key, i) => (IFakeAgentResponder)new RecordingResponder(
                key, string.Create(CultureInfo.InvariantCulture, $"{{\"probability\": {Predictions[i]}, \"basis\": \"fixture\"}}")))
            .ToArray();
        return FixtureFlowApp.Create(api, new PositionLimit(), forecasters).WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddPipelinePack(new ScoredFixturePack());
            s.AddSingleton(script);
            s.AddPipelineStageHandler<ScoredResolveHandler>(ScoredFixturePack.ResolveHandler);
        }));
    }

    private static async Task<Guid> RunAsync(WebApplicationFactory<Program> app, ProjectFixture fixture)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = ScoredFixturePack.PipelineId, approvalMode = "advisory", inputs = new { question = "Will it rain in Leeds tomorrow?" } },
                Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return run.Id;
    }

    private static Task<List<OutcomeScore>> ScoresAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().Where(s => s.PipelineRunId == runId).OrderBy(s => s.CreatedAt).ThenBy(s => s.Branch).ToListAsync(Ct));

    [Fact]
    public async Task FR395_FR396_hit_1_on_three_branches_stores_0_16_0_04_0_49_each_with_its_branch_and_source_stage_resolve()
    {
        var script = new ResolveScript { Outcomes = [new OutcomeObservation("hit", 1) { Note = "It rained." }, new OutcomeObservation("settled", 1)] };
        await using var app = App(factory, script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "scored");

        var runId = await RunAsync(app, fixture);

        var run = await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));
        Assert.Equal(GenericRunStatus.Completed, run.Status);

        // FR-395: the handler got the run's current declared scores (none yet).
        Assert.Empty(Assert.Single(script.Facts)!.Scores);

        // §4.86: one current score per branch, on the branch's producer, with source stage:resolve.
        var producers = await ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking()
            .Where(r => r.PipelineRunId == runId && r.Stage == "forecast").ToDictionaryAsync(r => r.Agent, r => r.Id, Ct));
        var hit = (await ScoresAsync(app, runId)).Where(s => s.Metric == "hit").OrderBy(s => Array.IndexOf(ScoredFixturePack.Forecasters, s.Branch)).ToList();
        Assert.Equal(
            [
                (ScoredFixturePack.Forecasters[0], 0.6, 0.16),
                (ScoredFixturePack.Forecasters[1], 0.8, 0.04),
                (ScoredFixturePack.Forecasters[2], 0.3, 0.49),
            ],
            hit.Select(s => (s.Branch!, s.Prediction!.Value, Math.Round(s.Score, 10))));
        Assert.All(hit, s =>
        {
            Assert.Equal(("stage:resolve", true, (DateTimeOffset?)null, (Guid?)null), (s.Source, s.MetricDeclared, s.SupersededAt, s.CreatedBy));
            Assert.Equal(producers[s.Branch!], s.AgentRunId);
            Assert.Equal("It rained.", s.Note);
        });

        // FR-395: settled's prediction is missing: skipped and noted on the stage execution, which still completed.
        Assert.DoesNotContain(await ScoresAsync(app, runId), s => s.Metric == "settled");
        var resolve = await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking().SingleAsync(e => e.PipelineRunId == runId && e.StageId == "resolve", Ct));
        Assert.Equal("completed", resolve.Outcome);
        Assert.Null(resolve.VetoFindings);
        var note = Assert.Single(JsonSerializer.Deserialize<string[]>(resolve.OutcomeNotes!)!);
        Assert.StartsWith("OUTCOME_TARGET_MISSING: ", note, StringComparison.Ordinal);
        Assert.Contains("'settled'", note, StringComparison.Ordinal);

        // FR-396: the API lists every branch row with its branch.
        var listed = await ProjectApi.ReadAsync<List<OutcomeScoreDto>>(await fixture.Viewer.Client.GetAsync($"/api/pipeline-runs/{runId}/outcomes", Ct));
        Assert.Equal(ScoredFixturePack.Forecasters.Order(StringComparer.Ordinal), listed.Select(s => s.Branch!).Order(StringComparer.Ordinal));
        Assert.All(listed, s => Assert.Equal(producers[s.Branch!], s.Target.AgentRunId));

        // The prompt comparison means each forecaster's own branch score.
        var stats = await ProjectApi.ReadAsync<List<PromptStatsDto>>(
            await fixture.Viewer.Client.GetAsync($"/api/pipelines/{ScoredFixturePack.PipelineId}/prompt-stats?projectId={fixture.Project.Id}", Ct));
        for (var i = 0; i < ScoredFixturePack.Forecasters.Length; i++)
        {
            var mean = stats.Single(s => s.AgentKey == ScoredFixturePack.Forecasters[i]).Outcomes.Single(o => o.Metric == "hit");
            Assert.Equal((1, Math.Round((1 - Predictions[i]) * (1 - Predictions[i]), 10)), (mean.Count, Math.Round(mean.MeanScore, 10)));
        }
    }

    [Fact]
    public async Task FR396_a_users_record_of_a_fan_out_metric_supersedes_every_branch_row()
    {
        await using var app = App(factory, new ResolveScript { Outcomes = [new OutcomeObservation("hit", 1)] });
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "scored");
        var runId = await RunAsync(app, fixture);

        var created = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/outcomes", new { metric = "hit", value = 0 }, Ct),
            HttpStatusCode.Created);

        Assert.Contains(created.Branch, ScoredFixturePack.Forecasters);
        var scores = await ScoresAsync(app, runId);
        Assert.Equal(6, scores.Count);
        Assert.All(scores.Where(s => s.Source == "stage:resolve"), s => Assert.NotNull(s.SupersededAt));
        var current = scores.Where(s => s.SupersededAt is null).OrderBy(s => Array.IndexOf(ScoredFixturePack.Forecasters, s.Branch)).ToList();
        Assert.Equal([0.36, 0.64, 0.09], current.Select(s => Math.Round(s.Score, 10)));
        Assert.All(current, s => Assert.Equal($"user:{fixture.Contributor.User!.Id}", s.Source));
    }

    [Fact]
    public async Task FR396_the_M78_index_allows_one_current_score_per_branch_and_refuses_a_second()
    {
        await using var app = App(factory, new ResolveScript { Outcomes = [new OutcomeObservation("hit", 1)] });
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "scored");
        var runId = await RunAsync(app, fixture);
        var existing = (await ScoresAsync(app, runId)).First(s => s.Branch == ScoredFixturePack.Forecasters[0]);

        OutcomeScore Copy(string? branch) => new()
        {
            PipelineRunId = runId,
            AgentRunId = existing.AgentRunId,
            Metric = "hit",
            Kind = existing.Kind,
            Value = 1,
            Prediction = existing.Prediction,
            Score = existing.Score,
            ObservedAt = existing.ObservedAt,
            Source = "user:test",
            CreatedAt = existing.CreatedAt,
            MetricDeclared = true,
            Branch = branch,
        };

        // A new branch, and then the first current row without a branch, are each allowed.
        await ProjectApi.WithDbAsync(app, async db =>
        {
            db.OutcomeScores.Add(Copy("sample-1"));
            db.OutcomeScores.Add(Copy(null));
            return await db.SaveChangesAsync(Ct);
        });

        foreach (var branch in (string?[])[ScoredFixturePack.Forecasters[0], null])
        {
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => ProjectApi.WithDbAsync(app, db =>
            {
                db.OutcomeScores.Add(Copy(branch));
                return db.SaveChangesAsync(Ct);
            }));
            Assert.Equal("23505", Assert.IsAssignableFrom<DbException>(error.InnerException).SqlState);
        }
    }

    [Fact]
    public async Task FR395_an_undeclared_metric_fails_the_stage_with_VALIDATION_and_records_nothing()
    {
        await using var app = App(factory, new ResolveScript { Outcomes = [new OutcomeObservation("hit", 1), new OutcomeObservation("rainfall_mm", 4)] });
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "scored");

        var runId = await RunAsync(app, fixture);

        Assert.Empty(await ScoresAsync(app, runId));
        var failed = await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Type == EngineJobTypes.StageRun && (j.Status == JobStatus.Failed || j.Status == JobStatus.Dead))
            .ToListAsync(Ct));
        var job = Assert.Single(failed);
        Assert.Contains("rainfall_mm", job.LastError, StringComparison.Ordinal);
        Assert.NotEqual(GenericRunStatus.Completed, (await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct))).Status);
    }
}
