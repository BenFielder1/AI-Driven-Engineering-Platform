using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Forecasting;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-410–FR-414: the main flow: the veto, grounding, isolated forecasters, combine and the brief.</summary>
public sealed partial class ForecastPackTests
{
    [Fact]
    public async Task FR411_a_closed_market_ends_the_run_vetoed_with_O1_before_any_agent_runs()
    {
        var script = new Script();
        var markets = new FakePredictionMarkets { Read = _ => S.Market(closed: true) };
        await using var app = App(script, markets);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await RunAsync(app, fixture);

        var row = await RowAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, "vetoed"), (row.Status, row.Outcome));
        Assert.Equal(
            [$"{ForecastingGuardNames.MarketOpen}: O1: market {S.Slug} is closed"],
            JsonSerializer.Deserialize<string[]>((await ExecutionAsync(app, runId, "snapshot")).VetoFindings!)!);
        Assert.Empty(script.Prompts);
        Assert.Empty(await ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking().Where(r => r.PipelineRunId == runId).ToListAsync(Ct)));
        Assert.Empty(await ArtifactsAsync(app, runId, ForecastingArtifacts.MarketPrice));
        Assert.Single(markets.Requests);
    }

    [Fact]
    public async Task FR408_FR411_an_unknown_market_fails_snapshot_with_MARKET_DATA_NOT_FOUND()
    {
        var markets = new FakePredictionMarkets
        {
            Read = m => throw new PredictionMarketException(MarketDataErrorCodes.NotFound, $"Polymarket has no market '{m}'."),
        };
        await using var app = App(new Script(), markets);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await RunAsync(app, fixture, S.Request("no-such-market"));

        var job = await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Status == JobStatus.Failed).SingleAsync(Ct));
        // The job fails with the stage error code (its last error starts with it), as other stage errors do.
        Assert.StartsWith(MarketDataErrorCodes.NotFound, job.LastError, StringComparison.Ordinal);
        // FR-621 (1.1.0): the message is the data source's (which request found nothing), the code is kept.
        Assert.Contains("Data source 'polymarket-market' request 'found' found nothing (HTTP 404).", job.LastError, StringComparison.Ordinal);
        Assert.Empty(await ArtifactsAsync(app, runId, ForecastingArtifacts.Market));
    }

    /// <summary>SPEC §6: the stage error reaches the engine API: the run's timeline shows <c>CODE: detail</c> on the failed
    /// <c>snapshot</c> stage's <c>stage_entered</c> item, so the UI can show the stage error copy.</summary>
    [Fact]
    public async Task Section_6_FR408_the_timeline_shows_MARKET_DATA_NOT_FOUND_on_the_snapshot_stage()
    {
        var markets = new FakePredictionMarkets
        {
            Read = m => throw new PredictionMarketException(MarketDataErrorCodes.NotFound, $"Polymarket has no market '{m}'."),
        };
        await using var app = App(new Script(), markets);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await RunAsync(app, fixture, S.Request("no-such-market"));

        var page = await ProjectApi.ReadAsync<PipelineTimelinePageDto>(
            await fixture.Viewer.Client.GetAsync($"/api/pipeline-runs/{runId}/timeline", Ct));
        var snapshot = Assert.Single(page.Items, i => i.Kind == PipelineTimelineKind.StageEntered && i.StageId == "snapshot");
        Assert.Equal(
            "MARKET_DATA_NOT_FOUND: market-snapshot input 'source': Data source 'polymarket-market' request 'found' found nothing (HTTP 404).",
            snapshot.Error);
        Assert.DoesNotContain(page.Items, i => i.Kind == PipelineTimelineKind.StageEntered && i.StageId != "snapshot");
    }

    [Fact]
    public async Task FR414_example_A_gives_the_expected_consensus_and_no_spread_warning()
    {
        var script = new Script();
        await using var app = App(script, new FakePredictionMarkets());
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await RunAsync(app, fixture);

        var row = await RowAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, (string?)null), (row.Status, row.Outcome));
        Assert.Equal(S.ConsensusA, Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Consensus)).Content);
        Assert.Null((await ExecutionAsync(app, runId, "combine")).VetoFindings);
        Assert.Equal(S.DeskBrief, Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.ForecastBrief)).Content.Trim());
        Assert.Contains("\"yesPrice\":0.48", Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.MarketPrice)).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR414_example_B_flags_the_spread_warning_on_the_combine_execution_and_the_run_completes()
    {
        var script = new Script(S.ExampleB);
        await using var app = App(script, new FakePredictionMarkets());
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await RunAsync(app, fixture);

        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, runId)).Status);
        var combine = await ExecutionAsync(app, runId, "combine");
        Assert.Equal(PipelineTransitionKinds.Advance, combine.Outcome);
        Assert.Equal(
            [$"{ForecastingGuardNames.Spread}: {S.SpreadWarningB}"],
            JsonSerializer.Deserialize<string[]>(combine.VetoFindings!)!);
        Assert.Contains("\"disagreement\":true", Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.Consensus)).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR413_no_forecaster_prompt_holds_the_yes_price_or_another_branchs_output_and_each_holds_only_its_own_instructions()
    {
        var script = new Script();
        await using var app = App(script, new FakePredictionMarkets());
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        await RunAsync(app, fixture);

        string[] intros = ["Base-Rate Forecaster", "News Forecaster", "Skeptic Forecaster"];
        for (var i = 0; i < 3; i++)
        {
            var prompt = Assert.Single(script.Forecasters[i].Prompts);
            Assert.DoesNotContain("0.48", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain("48%", prompt, StringComparison.Ordinal);
            Assert.Contains(S.Question, prompt, StringComparison.Ordinal);
            Assert.Contains("put the chance of rain in London on Friday at 70%", prompt, StringComparison.Ordinal);
            Assert.Contains(intros[i], prompt, StringComparison.Ordinal);
            Assert.All(intros.Where((_, j) => j != i), other => Assert.DoesNotContain(other, prompt, StringComparison.Ordinal));
            Assert.All(S.ExampleA.Where((_, j) => j != i), p => Assert.DoesNotContain(S.Forecast(p).Trim(), prompt, StringComparison.Ordinal));
        }

        // The desk writer, after combine, does see the price.
        Assert.Contains("0.48", Assert.Single(script.Writer.Prompts), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR412_a_news_brief_with_a_changed_number_is_retried_with_N3_as_feedback()
    {
        var script = new Script { Analyst = Script.Sequence(ForecastingAgents.NewsAnalyst, S.NewsBriefAttemptOne, S.NewsBrief) };
        await using var app = App(script, new FakePredictionMarkets());
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        var runId = await RunAsync(app, fixture);

        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, runId)).Status);
        Assert.Equal(2, script.Analyst.Prompts.Count);
        Assert.Contains("N3: f1 states \"75\", which isn't in its quote", script.Analyst.Prompts[1], StringComparison.Ordinal);
        Assert.Equal(S.NewsBrief.Trim(), (await ArtifactsAsync(app, runId, ForecastingArtifacts.NewsBrief)).Last().Content.Trim());
    }
}
