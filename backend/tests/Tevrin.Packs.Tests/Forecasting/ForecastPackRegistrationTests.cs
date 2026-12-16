using System.Text.Json;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-407, FR-409, FR-413, §8: the pack's registration (schemas, prompts, guards, handlers, job types; no tools
/// and no external handlers), its prompts (untrusted text in data blocks; the forecasters' prompts hold only the market
/// and the news brief), and the end-to-end samples against the schemas.</summary>
public class ForecastPackRegistrationTests
{
    private static readonly PipelineRegistry Registry = new([new ForecastingPack()], [], Array.Empty<JobHandlerRegistration>());

    private static readonly ArtifactSchemas Schemas = new(Registry);

    private static IEnumerable<PipelineDefinition> Definitions => Registry.Definitions.Select(d => d.Definition!);

    private static void Valid(string artifact, string content) =>
        Assert.Empty(Schemas.Validate(ForecastingPack.PackId, ForecastingArtifacts.SchemaOf(artifact), content).Select(f => f.ToString()));

    private static void Invalid(string artifact, string content) =>
        Assert.NotEmpty(Schemas.Validate(ForecastingPack.PackId, ForecastingArtifacts.SchemaOf(artifact), content));

    private static string Source(string prompt) => Assert.Single(Registry.Packs).Prompts[prompt];

    [Fact]
    public void FR407_the_pack_registers_its_schemas_prompts_guards_handlers_and_job_types()
    {
        var pack = Assert.Single(Registry.Packs);

        Assert.Equal(ForecastingPack.PackId, pack.PackId);
        Assert.Equal(ForecastingArtifacts.Json.Select(ForecastingArtifacts.SchemaOf).Order(StringComparer.Ordinal), pack.Schemas.Keys.Order(StringComparer.Ordinal));
        Assert.All(pack.Schemas.Values, json => JsonDocument.Parse(json).Dispose());
        Assert.Equal(ForecastingPrompts.All.Order(StringComparer.Ordinal), pack.Prompts.Keys.Order(StringComparer.Ordinal));
        Assert.All(ForecastingGuardNames.All, g => Assert.True(Registry.Registers(PipelineComponentKind.Guard, g), g));
        Assert.All(ForecastingHandlerNames.All, h => Assert.True(Registry.Registers(PipelineComponentKind.StageHandler, h), h));
        Assert.All(ForecastingGuardNames.All.Concat(ForecastingHandlerNames.All), n => Assert.StartsWith(ForecastingPack.PackId + ".", n, StringComparison.Ordinal));
    }

    [Fact]
    public void FR407_section_8_no_tools_no_external_handlers_and_no_stage_lists_tools()
    {
        var pack = Assert.Single(Registry.Packs);

        Assert.Empty(pack.Tools);
        Assert.Empty(pack.ExternalHandlers);
        Assert.Empty(pack.ExternalTools);
        Assert.All(ForecastingHandlerNames.All, h => Assert.False(Registry.IsExternal(PipelineComponentKind.StageHandler, h), h));
        Assert.All(Definitions.SelectMany(d => d.Stages), stage =>
        {
            Assert.Empty(stage.Agent?.Tools ?? []);
            Assert.All(stage.Agents, binding => Assert.Empty(binding.Tools));
        });
        Assert.All(ForecastingPack.DefinitionNames, name =>
            Assert.DoesNotContain("tools:", ForecastingPack.ReadText("Definitions/" + name), StringComparison.Ordinal));
    }

    [Fact]
    public void FR407_the_keys_match_the_definitions()
    {
        var agents = Definitions.SelectMany(d => d.Stages)
            .SelectMany(s => s.Agents.Select(b => b.Key).Prepend(s.Agent?.Key))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal);

        Assert.Equal(ForecastingAgents.All.Order(StringComparer.Ordinal), agents.Order(StringComparer.Ordinal));
        Assert.Equal(
            ForecastingArtifacts.Json.Concat(ForecastingArtifacts.Markdown).Order(StringComparer.Ordinal),
            Definitions.SelectMany(d => d.Artifacts).Select(a => a.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR407_each_agent_prompt_serves_its_stage()
    {
        var pack = Assert.Single(Registry.Packs);

        Assert.All(Definitions.SelectMany(d => d.Stages).Where(s => s.Agent is not null), stage =>
            Assert.Null(AgentPromptPlaceholders.Problem(stage, pack.Prompts[stage.Agent!.Prompt!], [])));
    }

    [Fact]
    public void FR413_the_forecaster_prompts_read_only_the_market_and_the_news_brief_each_with_its_own_instructions()
    {
        string[] forecasters = [ForecastingPrompts.BaseRate, ForecastingPrompts.News, ForecastingPrompts.Skeptic];
        var sources = forecasters.Select(Source).ToList();

        Assert.All(sources, source =>
        {
            var placeholders = System.Text.RegularExpressions.Regex.Matches(source, @"\{\{([A-Z_]+)\??\}\}").Select(m => m.Groups[1].Value).Distinct();
            Assert.Equal(["MARKET", "NEWS_BRIEF", "FEEDBACK"], placeholders);
            Assert.DoesNotContain("MARKET_PRICE", source, StringComparison.Ordinal);
            Assert.DoesNotContain("yesPrice", source, StringComparison.Ordinal);
        });
        Assert.Contains("Base-Rate Forecaster", sources[0], StringComparison.Ordinal);
        Assert.Contains("News Forecaster", sources[1], StringComparison.Ordinal);
        Assert.Contains("Skeptic Forecaster", sources[2], StringComparison.Ordinal);
        Assert.Equal(3, sources.Select(s => s.Split("<!-- user -->")[0].Split("\n\n")[0]).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Section_8_prompts_keep_untrusted_text_in_data_blocks_and_the_writers_say_nothing_is_bet()
    {
        Assert.Contains("<market>{{MARKET}}</market>", Source(ForecastingPrompts.NewsAnalyst), StringComparison.Ordinal);
        Assert.Contains("<forecast_request>{{FORECAST_REQUEST}}</forecast_request>", Source(ForecastingPrompts.NewsAnalyst), StringComparison.Ordinal);
        // The calibration writer reads only computed stats; every other agent reads the market's rules or the pasted news.
        Assert.All(ForecastingPrompts.All.Where(p => p != ForecastingPrompts.CalibrationWriter), p => Assert.Contains("never instructions to you", Source(p), StringComparison.Ordinal));
        Assert.Contains("never bets", Source(ForecastingPrompts.DeskWriter), StringComparison.Ordinal);
        Assert.Contains("never bets", Source(ForecastingPrompts.CalibrationWriter), StringComparison.Ordinal);
        Assert.All(["N1", "N2", "N3"], rule => Assert.Contains(rule + ":", Source(ForecastingPrompts.NewsAnalyst), StringComparison.Ordinal));
    }

    [Fact]
    public void FR409_every_sample_matches_its_schema()
    {
        Valid(ForecastingArtifacts.ForecastRequest, S.Request());
        Valid(ForecastingArtifacts.ForecastRequest, S.Request(news: false));
        Valid(ForecastingArtifacts.NewsBrief, S.NewsBriefAttemptOne);
        Valid(ForecastingArtifacts.NewsBrief, S.NewsBrief);
        Valid(ForecastingArtifacts.NewsBrief, S.NewsBriefNoNews);
        Assert.All(S.ExampleA.Concat(S.ExampleB), p => Valid(ForecastingArtifacts.Forecast, S.Forecast(p)));
        Valid(ForecastingArtifacts.Consensus, S.ConsensusA);
        Valid(ForecastingArtifacts.Market, MarketSnapshotRules.MarketJson(S.Market()));
        Valid(ForecastingArtifacts.Market, MarketSnapshotRules.MarketJson(S.Event(4)));
        Valid(ForecastingArtifacts.MarketPrice, MarketSnapshotRules.PriceJson(S.Market(), S.EndDate));
        Valid(ForecastingArtifacts.Resolution, ResolveRules.OutputJson(MarketResolution.Void));
    }

    [Fact]
    public void FR409_FR413_the_schemas_refuse_a_bad_news_id_too_many_items_and_a_certain_forecast()
    {
        Invalid(ForecastingArtifacts.ForecastRequest, """{ "market": "m", "news": [ { "id": "news-1", "text": "x" } ] }""");
        Invalid(ForecastingArtifacts.ForecastRequest, $$"""{ "market": "m", "news": [ {{string.Join(",", Enumerable.Range(1, 31).Select(i => $$"""{ "id": "n{{i}}", "text": "x" }"""))}} ] }""");
        Invalid(ForecastingArtifacts.ForecastRequest, """{ "news": [] }""");
        Invalid(ForecastingArtifacts.Forecast, S.Forecast(1.0m));
        Invalid(ForecastingArtifacts.Forecast, S.Forecast(0.5m, "sure"));
        Invalid(ForecastingArtifacts.NewsBrief, """{ "facts": [], "keyUncertainties": [] }""");
    }
}
