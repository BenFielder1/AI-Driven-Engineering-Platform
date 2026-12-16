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
/// </summary>
public sealed partial class ForecastPackTests
{
    private const string Forecast090Hash = "7a4ed9e7852256dea56565e8f1a2e33ae1d2d9e8eabec481255e609549c715ea";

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
        Assert.Contains("Polymarket has no market 'no-such-market'.", job.LastError, StringComparison.Ordinal);
        Assert.Equal(Forecast090Hash, (await RowAsync(app, runId)).DefinitionHash);
    }

    /// <summary>Starts a run and pins it to the stored 0.9.0 definition before it is driven.</summary>
    private static async Task<Guid> StartPinnedTo090Async(WebApplicationFactory<Program> app, ProjectFixture fixture, string? request = null)
    {
        var runId = await StartAsync(fixture, request);
        var parsed = PipelineDefinitionLoader.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", "forecast.0.9.0.pipeline.yaml"), Ct));
        var definition = parsed.Definition!;
        Assert.Equal(Forecast090Hash, DefinitionHash.Compute(definition));
        var json = DefinitionHash.CanonicalJson(definition);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pipeline_definitions (hash, pipeline_id, version, pack_id, canonical_json, created_at) VALUES ({Forecast090Hash}, {definition.Pipeline}, {definition.Version}, {ForecastingPack.PackId}, CAST({json} AS jsonb), now()) ON CONFLICT DO NOTHING",
                Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE pipeline_runs SET definition_hash = {Forecast090Hash} WHERE id = {runId}", Ct);
        });
        return runId;
    }
}
