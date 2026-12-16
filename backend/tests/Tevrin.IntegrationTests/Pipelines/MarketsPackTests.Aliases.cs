using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.MarketData.Alpaca;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Markets;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-517, FR-518, FR-519 (1.0.0, §4.121): a market research run pinned to the stored 0.9.0 <c>market-research</c>
/// definition (version 1, naming <c>markets.universe</c> and <c>markets.record</c>, neither of which is registered any more)
/// proceeds through the aliases: the universe rule vetoes under the old name and the record computation writes 0.9.0's
/// decision record byte for byte. The price snapshot stays compiled (MarketsRules), so with no Alpaca keys it still fails
/// with <c>MARKET_DATA_UNAVAILABLE</c> and the adapter's message.
/// </summary>
public sealed partial class MarketsPackTests
{
    private const string MarketResearch090Hash = "38199de2369e3669a9685af775ca0b9ab8ecb41b14e3d0fd56563f6ebc6dc5ee";

    [Fact]
    public async Task FR519_a_run_pinned_to_0_9_0_is_vetoed_by_universe_under_the_old_name()
    {
        var script = new Script();
        await using var app = App(script, new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var runId = await StartPinnedTo090Async(app, fixture, S.Request("GME"));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var row = await RowAsync(app, runId);
        Assert.Equal((MarketResearch090Hash, GenericRunStatus.Completed, "vetoed"), (row.DefinitionHash, row.Status, row.Outcome));
        Assert.Equal([$"{MarketsGuardNames.Universe}: U2: GME is on the desk's restricted list"], Findings(await ExecutionAsync(app, runId, "snapshot")));
        Assert.Empty(script.Prompts);
    }

    [Fact]
    public async Task FR519_a_run_pinned_to_0_9_0_records_the_0_9_0_decision_record_through_the_alias()
    {
        await using var app = App(new Script(), new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var runId = await StartPinnedTo090Async(app, fixture);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var row = await RowAsync(app, runId);
        Assert.Equal((MarketResearch090Hash, GenericRunStatus.Completed), (row.DefinitionHash, row.Status));
        Assert.Equal(
            $$"""{"action":"buy","symbol":"NVDA","entryClose":100.00,"entryDate":"2030-12-02","sizePct":4,"stopPct":10,"horizonDays":30,"upProbability":0.65,"summary":"The bull case answers the stretch.","runId":"{{runId:D}}"}""",
            Assert.Single(await ArtifactsAsync(app, runId, MarketsArtifacts.DecisionRecord)).Content);
    }

    [Fact]
    public async Task FR517_FR519_without_alpaca_keys_a_run_pinned_to_0_9_0_still_fails_with_MARKET_DATA_UNAVAILABLE()
    {
        await using var app = App(new Script(), prices: null);
        using var fixture = await DeskAsync(app);

        var runId = await StartPinnedTo090Async(app, fixture);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var job = await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Status == JobStatus.Failed).SingleAsync(Ct));
        Assert.StartsWith(MarketDataErrorCodes.Unavailable, job.LastError, StringComparison.Ordinal);
        Assert.Contains(AlpacaPriceHistorySource.NotConfigured, job.LastError, StringComparison.Ordinal);
        Assert.Equal(MarketResearch090Hash, (await RowAsync(app, runId)).DefinitionHash);
    }

    /// <summary>Starts a run and pins it to the stored 0.9.0 definition before it is driven.</summary>
    private static async Task<Guid> StartPinnedTo090Async(WebApplicationFactory<Program> app, ProjectFixture fixture, string? request = null)
    {
        var runId = await StartAsync(fixture, request: request);
        var parsed = PipelineDefinitionLoader.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", "market-research.0.9.0.pipeline.yaml"), Ct));
        var definition = parsed.Definition!;
        Assert.Equal(MarketResearch090Hash, DefinitionHash.Compute(definition));
        var json = DefinitionHash.CanonicalJson(definition);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO pipeline_definitions (hash, pipeline_id, version, pack_id, canonical_json, created_at) VALUES ({MarketResearch090Hash}, {definition.Pipeline}, {definition.Version}, {MarketsPack.PackId}, CAST({json} AS jsonb), now()) ON CONFLICT DO NOTHING",
                Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE pipeline_runs SET definition_hash = {MarketResearch090Hash} WHERE id = {runId}", Ct);
        });
        return runId;
    }
}
