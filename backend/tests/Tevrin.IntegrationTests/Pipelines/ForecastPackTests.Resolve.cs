using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Forecasting;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-415, FR-416, FR-396: the daily resolution check, its Brier scores, prompt comparison and calibration.</summary>
public sealed partial class ForecastPackTests
{
    private static readonly DateTimeOffset T0 = new(2030, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private static Task<List<OutcomeScore>> ScoresAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking()
            .Where(s => s.PipelineRunId == runId && s.SupersededAt == null).OrderBy(s => s.Metric).ThenBy(s => s.Branch).ToListAsync(Ct));

    /// <summary>Runs every follow-up check due on <paramref name="day"/> after <see cref="T0"/>.</summary>
    private static async Task RunChecksAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, TriggerClock clock, int day)
    {
        clock.Set(T0.AddDays(day));
        var due = await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id);
        Assert.NotEmpty(due);
        foreach (var job in due)
        {
            Assert.Equal(($"followup:1d#{day}", T0.AddDays(day)), (StageRunPayload.Parse(job.Payload)?.FollowUp, job.RunAfter));
            await AgentJobs.RunAsync(app, job);
        }
    }

    [Fact]
    public async Task FR415_FR396_a_market_resolving_yes_on_day_3_waits_twice_then_scores_every_forecaster_the_desk_and_the_market()
    {
        var resolved = false;
        var markets = new FakePredictionMarkets { Read = _ => resolved ? S.Market(closed: true, resolution: MarketResolution.Yes) : S.Market() };
        var clock = new TriggerClock(T0);
        await using var app = App(new Script(), markets, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);
        var runId = await RunAsync(app, fixture);
        Assert.Equal((GenericRunStatus.Completed, (DateTimeOffset?)T0), ((await RowAsync(app, runId)).Status, (await RowAsync(app, runId)).CompletedAt));

        await RunChecksAsync(app, fixture, clock, 1);
        await RunChecksAsync(app, fixture, clock, 2);
        Assert.Empty(await ScoresAsync(app, runId));
        resolved = true;
        await RunChecksAsync(app, fixture, clock, 3);

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        var checks = await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == "resolve").OrderBy(e => e.EnteredAt).ToListAsync(Ct));
        Assert.Equal(["waiting", "waiting", "completed"], checks.Select(e => e.Outcome));
        var resolution = Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Resolution));
        Assert.Equal(("""{"resolution":"yes"}""", "followup:1d#3"), (resolution.Content, resolution.Variant));

        // §4.95 example A: forecasters 0.1444, 0.2025 and 0.0841 (one row per branch), desk 0.139129, market 0.2704.
        var scores = await ScoresAsync(app, runId);
        Assert.All(scores, s => Assert.Equal(("stage:resolve", 1.0), (s.Source, s.Value)));
        Assert.Equal(
            [(ForecastingMetrics.Desk, (string?)null, 0.139129), (ForecastingMetrics.Market, null, 0.2704)],
            scores.Where(s => s.Branch is null).Select(s => (s.Metric, s.Branch, Math.Round(s.Score, 6))));
        var forecasters = scores.Where(s => s.Metric == ForecastingMetrics.Forecasters).ToDictionary(s => s.Branch!, s => Math.Round(s.Score, 6));
        Assert.Equal(
            new Dictionary<string, double> { [ForecastingAgents.BaseRate] = 0.1444, [ForecastingAgents.News] = 0.2025, [ForecastingAgents.Skeptic] = 0.0841 },
            forecasters);

        // FR-396: prompt comparison shows the mean forecasters score for each forecaster key.
        var stats = await ProjectApi.ReadAsync<List<PromptStatsDto>>(
            await fixture.Viewer.Client.GetAsync($"/api/pipelines/{ForecastingPack.ForecastPipelineId}/prompt-stats?projectId={fixture.Project.Id}", Ct));
        foreach (var (agent, score) in forecasters)
        {
            var mean = stats.Single(s => s.AgentKey == agent).Outcomes.Single(o => o.Metric == ForecastingMetrics.Forecasters);
            Assert.Equal((1, score), (mean.Count, Math.Round(mean.MeanScore, 6)));
        }

        // One market request each in snapshot and price, and one per daily check (SPEC §8).
        Assert.Equal(5, markets.Requests.Count);
    }

    /// <summary>D-0.9.0-30: a run that ended vetoed schedules no follow-ups, so no resolve check (and no market request)
    /// ever runs on it. The check's own no-consensus guard stays as a defence.</summary>
    [Fact]
    public async Task FR415_a_vetoed_run_schedules_no_resolve_check()
    {
        var markets = new FakePredictionMarkets { Read = _ => S.Market(closed: true) };
        var clock = new TriggerClock(T0);
        await using var app = App(new Script(), markets, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);
        var runId = await RunAsync(app, fixture);
        Assert.Equal("vetoed", (await RowAsync(app, runId)).Outcome);

        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
        Assert.Single(markets.Requests);
        Assert.Empty(await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == "resolve").ToListAsync(Ct)));
    }

    [Fact]
    public async Task FR415_a_void_market_records_nothing_and_completes_and_a_data_failure_keeps_the_next_check_due()
    {
        var day = 0;
        var markets = new FakePredictionMarkets
        {
            Read = _ => day switch
            {
                0 => S.Market(),
                1 => throw new PredictionMarketException(MarketDataErrorCodes.Unavailable, "Polymarket timed out."),
                _ => S.Market(closed: true, resolution: MarketResolution.Void),
            },
        };
        var clock = new TriggerClock(T0);
        await using var app = App(new Script(), markets, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);
        var runId = await RunAsync(app, fixture);

        day = 1;
        await RunChecksAsync(app, fixture, clock, 1);
        day = 2;
        await RunChecksAsync(app, fixture, clock, 2);

        var checks = await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking()
            .Where(e => e.PipelineRunId == runId && e.StageId == "resolve").OrderBy(e => e.EnteredAt).ToListAsync(Ct));
        Assert.Equal(["failed", "completed"], checks.Select(e => e.Outcome));
        Assert.Empty(await ScoresAsync(app, runId));
        Assert.Equal("""{"resolution":"void"}""", Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Resolution)).Content);
        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
    }

    /// <summary>FR-416; FR-627 (1.1.0): also for a calibration run pinned to the 1.0.0 definition (version 1), whose
    /// <c>forecasting.calibration-stats</c> stage, with its own <c>from_runs</c> input, runs the calibration-stats
    /// computation through the alias and its <c>runs</c> input: the same stats.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR416_FR627_the_worked_example_gives_the_expected_calibration_stats(bool pinnedTo100)
    {
        // §4.96: run A (example A, Yes), run B (0.20, 0.35 and 0.10 against a price of 0.30, No) and run C (unresolved).
        var script = new Script();
        var replies = new Dictionary<string, decimal[]> { ["a"] = S.ExampleA, ["b"] = [0.20m, 0.35m, 0.10m], ["c"] = [0.5m, 0.5m, 0.5m] };
        var forecasters = ForecastingAgents.Forecasters.Select((agent, i) => Script.Sequence(agent, [.. replies.Values.Select(p => S.Forecast(p[i]))])).ToArray();
        var resolutions = new Dictionary<string, MarketResolution?> { ["a"] = MarketResolution.Yes, ["b"] = MarketResolution.No, ["c"] = null };
        var prices = new Dictionary<string, decimal> { ["a"] = S.YesPrice, ["b"] = 0.30m, ["c"] = 0.5m };
        var settled = false;
        var markets = new FakePredictionMarkets
        {
            Read = slug => S.Market(closed: settled && resolutions[slug] is not null, resolution: settled ? resolutions[slug] : null) with
            {
                Slug = slug,
                YesPrice = prices[slug],
            },
        };
        var clock = new TriggerClock(T0);
        await using var app = AgentJobs.WithResponders(factory, [script.Analyst, .. forecasters, script.Writer, script.Calibration])
            .WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            {
                s.AddSingleton<IPredictionMarketSource>(markets);
                s.AddSingleton<Tevrin.Engine.Runtime.Tools.IHttpToolTransport>(markets);
                s.AddSingleton<TimeProvider>(clock);
            }));
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);
        foreach (var slug in replies.Keys)
        {
            await RunAsync(app, fixture, S.Request(slug));
        }

        settled = true;
        await RunChecksAsync(app, fixture, clock, 1);

        var calibration = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs", new { pipelineId = ForecastingPack.CalibrationPipelineId, approvalMode = "autonomous" }, Ct),
            HttpStatusCode.Created);
        if (pinnedTo100)
        {
            await PinAsync(app, calibration.Id, "forecast-calibration.1.0.0.pipeline.yaml", Calibration100Hash);
        }

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        if (pinnedTo100)
        {
            Assert.Equal(Calibration100Hash, (await RowAsync(app, calibration.Id)).DefinitionHash);
        }

        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, calibration.Id)).Status);
        Assert.Equal(S.CalibrationStatsExpected, Assert.Single(await ArtifactsAsync(app, calibration.Id, ForecastingArtifacts.CalibrationStats)).Content);
        Assert.Contains(S.CalibrationStatsExpected, Assert.Single(script.Calibration.Prompts), StringComparison.Ordinal);
        Assert.Single(await ArtifactsAsync(app, calibration.Id, ForecastingArtifacts.CalibrationReport));
    }
}
