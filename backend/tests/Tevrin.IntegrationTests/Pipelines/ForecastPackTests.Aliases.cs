using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Forecasting;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-517, FR-518, FR-519 (1.0.0, §4.121): a forecast run pinned to the stored 0.9.0 <c>forecast</c> definition (version
/// 1, naming <c>forecasting.market-open</c>, <c>forecasting.combine</c> and <c>forecasting.spread</c>, none of which is
/// registered any more) proceeds through the aliases: the rules veto, combine and warn exactly as the 0.9.0 guards and
/// handler did. Its daily <c>forecasting.resolve</c> check stays compiled (ForecastingRules), so a run waiting on it runs
/// the next check by that name and records the same outcomes; and an unknown market is still <c>MARKET_DATA_NOT_FOUND</c>.
/// FR-627 (1.1.0): a run pinned to the 1.0.0 definition resolves after the upgrade and records its outcomes once.
/// </summary>
public sealed partial class ForecastPackTests
{
    private const string Forecast090Hash = "7a4ed9e7852256dea56565e8f1a2e33ae1d2d9e8eabec481255e609549c715ea";

    /// <summary>FR-627 (1.1.0): the 1.0.0 (version 2) definition, naming <c>forecasting.news-grounding</c>.</summary>
    private const string Forecast100Hash = "5b77145cfd3c7c1836722327f7b07e38ff0ab27aa18ebcb62bf20d2f92e9318e";

    /// <summary>FR-627 (1.1.0): the 1.0.0 (version 1) <c>forecast-calibration</c> definition, naming
    /// <c>forecasting.calibration-stats</c> with its stage <c>from_runs</c> input.</summary>
    private const string Calibration100Hash = "6dbc16cfaa8e0a68a3522696b408b0fffb4f175e0588649ebe3e8764d81bcbd0";

    [Fact]
    public async Task FR519_a_run_pinned_to_0_9_0_waiting_on_its_daily_resolve_check_combines_through_the_aliases_and_records_the_same_outcomes()
    {
        var resolved = false;
        var markets = new FakePredictionMarkets { Read = _ => resolved ? S.Market(closed: true, resolution: MarketResolution.Yes) : S.Market() };
        var clock = new TriggerClock(T0);
        await using var app = App(new Script(S.ExampleA), markets, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await StartPinnedTo090Async(app, fixture);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        // combine (via forecasting.combine) wrote 0.9.0's consensus, and spread (via forecasting.spread) found nothing.
        var row = await RowAsync(app, runId);
        Assert.Equal((Forecast090Hash, GenericRunStatus.Completed), (row.DefinitionHash, row.Status));
        Assert.Equal(S.ConsensusA, Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Consensus)).Content);
        Assert.Null((await ExecutionAsync(app, runId, "combine")).VetoFindings);

        // The run waits on its daily check, then (as when 1.0.0 is deployed mid-wait) the next check resolves it.
        await RunChecksAsync(app, fixture, clock, 1);
        Assert.Empty(await ScoresAsync(app, runId));
        resolved = true;
        await RunChecksAsync(app, fixture, clock, 2);

        Assert.Equal("""{"resolution":"yes"}""", Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Resolution)).Content);
        var scores = await ScoresAsync(app, runId);
        Assert.All(scores, s => Assert.Equal(("stage:resolve", 1.0), (s.Source, s.Value)));
        Assert.Equal(
            [(ForecastingMetrics.Desk, (string?)null, 0.139129), (ForecastingMetrics.Market, null, 0.2704)],
            scores.Where(s => s.Branch is null).Select(s => (s.Metric, s.Branch, Math.Round(s.Score, 6))));
        Assert.Equal(
            new Dictionary<string, double> { [ForecastingAgents.BaseRate] = 0.1444, [ForecastingAgents.News] = 0.2025, [ForecastingAgents.Skeptic] = 0.0841 },
            scores.Where(s => s.Metric == ForecastingMetrics.Forecasters).ToDictionary(s => s.Branch!, s => Math.Round(s.Score, 6)));
    }

    [Fact]
    public async Task FR519_a_run_pinned_to_0_9_0_is_vetoed_by_market_open_and_warned_by_spread_under_the_old_names()
    {
        var markets = new FakePredictionMarkets { Read = _ => S.Market(closed: true) };
        await using var app = App(new Script(), markets);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var vetoed = await StartPinnedTo090Async(app, fixture);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.Equal((Forecast090Hash, GenericRunStatus.Completed, "vetoed"), ((await RowAsync(app, vetoed)).DefinitionHash, (await RowAsync(app, vetoed)).Status, (await RowAsync(app, vetoed)).Outcome));
        Assert.Equal(
            [$"{ForecastingGuardNames.MarketOpen}: O1: market {S.Slug} is closed"],
            JsonSerializer.Deserialize<string[]>((await ExecutionAsync(app, vetoed, "snapshot")).VetoFindings!)!);

        await using var spreadApp = App(new Script(S.ExampleB), new FakePredictionMarkets());
        using var spreadFixture = await ProjectApi.EngineFixtureAsync(spreadApp, ForecastingPack.PackId);
        var warned = await StartPinnedTo090Async(spreadApp, spreadFixture);
        await FixtureLinearApp.DriveAsync(spreadApp, spreadFixture.Project.Id);

        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(spreadApp, warned)).Status);
        Assert.Equal(
            [$"{ForecastingGuardNames.Spread}: {S.SpreadWarningB}"],
            JsonSerializer.Deserialize<string[]>((await ExecutionAsync(spreadApp, warned, "combine")).VetoFindings!)!);
    }

    [Fact]
    public async Task FR517_FR519_an_unknown_market_on_a_run_pinned_to_0_9_0_is_still_MARKET_DATA_NOT_FOUND()
    {
        var markets = new FakePredictionMarkets
        {
            Read = m => throw new PredictionMarketException(MarketDataErrorCodes.NotFound, $"Polymarket has no market '{m}'."),
        };
        await using var app = App(new Script(), markets);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await StartPinnedTo090Async(app, fixture, S.Request("no-such-market"));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var job = await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Status == JobStatus.Failed).SingleAsync(Ct));
        Assert.StartsWith(MarketDataErrorCodes.NotFound, job.LastError, StringComparison.Ordinal);
        // FR-621 (1.1.0): the message is the data source's (which request found nothing), the code is kept.
        Assert.Contains("Data source 'polymarket-market' request 'found' found nothing (HTTP 404).", job.LastError, StringComparison.Ordinal);
        Assert.Equal(Forecast090Hash, (await RowAsync(app, runId)).DefinitionHash);
    }

    [Fact]
    public async Task FR627_a_forecast_pinned_to_1_0_0_that_resolves_after_the_upgrade_records_its_outcomes_once()
    {
        var resolved = false;
        var markets = new FakePredictionMarkets { Read = _ => resolved ? S.Market(closed: true, resolution: MarketResolution.Yes) : S.Market() };
        var clock = new TriggerClock(T0);
        await using var app = App(new Script(S.ExampleA), markets, clock);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        // Started on 1.0.0 (version 2, naming forecasting.news-grounding, now the news-grounding rule through its alias).
        var runId = await StartPinnedAsync(app, fixture, "forecast.1.0.0.pipeline.yaml", Forecast100Hash);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        Assert.Equal((Forecast100Hash, GenericRunStatus.Completed), ((await RowAsync(app, runId)).DefinitionHash, (await RowAsync(app, runId)).Status));
        Assert.Equal(S.ConsensusA, Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Consensus)).Content);

        // Waiting on its daily check across the upgrade, it resolves on day 2 and records each outcome once.
        await RunChecksAsync(app, fixture, clock, 1);
        Assert.Empty(await ScoresAsync(app, runId));
        resolved = true;
        await RunChecksAsync(app, fixture, clock, 2);

        Assert.Equal("""{"resolution":"yes"}""", Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Resolution)).Content);
        var scores = await ScoresAsync(app, runId);
        Assert.Equal(5, scores.Count);
        Assert.Equal(scores.Count, scores.Select(s => (s.Metric, s.Branch)).Distinct().Count());
        Assert.Equal(
            [(ForecastingMetrics.Desk, (string?)null, 0.139129), (ForecastingMetrics.Market, null, 0.2704)],
            scores.Where(s => s.Branch is null).Select(s => (s.Metric, s.Branch, Math.Round(s.Score, 6))));
        var all = await ProjectApi.WithDbAsync(app, db => db.OutcomeScores.AsNoTracking().CountAsync(s => s.PipelineRunId == runId, Ct));
        Assert.Equal(5, all);
        Assert.Empty(await FixtureLinearApp.QueuedFollowUpJobsAsync(app, fixture.Project.Id));
    }

    /// <summary>Starts a run and pins it to the stored 0.9.0 definition before it is driven.</summary>
    private static Task<Guid> StartPinnedTo090Async(WebApplicationFactory<Program> app, ProjectFixture fixture, string? request = null) =>
        StartPinnedAsync(app, fixture, "forecast.0.9.0.pipeline.yaml", Forecast090Hash, request);

    /// <summary>Starts a run and pins it to the stored definition in <paramref name="file"/> before it is driven.</summary>
    private static async Task<Guid> StartPinnedAsync(
        WebApplicationFactory<Program> app, ProjectFixture fixture, string file, string hash, string? request = null)
    {
        var runId = await StartAsync(fixture, request);
        await PinAsync(app, runId, file, hash);
        return runId;
    }

    /// <summary>Pins run <paramref name="runId"/> to the stored definition in <paramref name="file"/>, before it is driven.</summary>
    private static async Task PinAsync(WebApplicationFactory<Program> app, Guid runId, string file, string hash)
    {
        var parsed = PipelineDefinitionLoader.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", file), Ct));
        var definition = parsed.Definition!;
        Assert.Equal(hash, DefinitionHash.Compute(definition));
        var json = DefinitionHash.CanonicalJson(definition);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pipeline_definitions (hash, pipeline_id, version, pack_id, canonical_json, created_at) VALUES ({hash}, {definition.Pipeline}, {definition.Version}, {ForecastingPack.PackId}, CAST({json} AS jsonb), now()) ON CONFLICT DO NOTHING",
                Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE pipeline_runs SET definition_hash = {hash} WHERE id = {runId}", Ct);
        });
    }
}
