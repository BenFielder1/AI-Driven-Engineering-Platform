using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121): the converted forecasting items are rules, each 0.9.0 name aliases the rule that
/// replaced it, and a run pinned to the 0.9.0 <c>forecast</c> definition (stored by its hash) is runnable through the
/// aliases: its old guard and handler names resolve to the same rule references version 2 names, and the units that stay
/// compiled (the snapshot, price, news grounding and the daily resolve check) keep their names.
/// </summary>
public class ForecastingAliasTests
{
    /// <summary>The 0.9.0 (version 1) <c>forecast</c> definition's hash, as runs started on 0.9.0 pinned it.</summary>
    public const string Forecast090Hash = "7a4ed9e7852256dea56565e8f1a2e33ae1d2d9e8eabec481255e609549c715ea";

    private static PipelineRegistry Registry() => new([new ForecastingPack()], [], Array.Empty<JobHandlerRegistration>());

    /// <summary>The 1.0.0 (version 1) <c>forecast-calibration</c> definition's hash, as runs started on 1.0.0 pinned it.</summary>
    public const string Calibration100Hash = "6dbc16cfaa8e0a68a3522696b408b0fffb4f175e0588649ebe3e8764d81bcbd0";

    /// <summary>The 1.0.0 (version 2) <c>forecast</c> definition's hash.</summary>
    public const string Forecast100Hash = "5b77145cfd3c7c1836722327f7b07e38ff0ab27aa18ebcb62bf20d2f92e9318e";

    /// <summary>The 1.0.0 definition read back as the resolver reads a stored row.</summary>
    private static PipelineDefinition Stored100()
    {
        var parsed = PipelineDefinitionLoader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "forecast.1.0.0.pipeline.yaml")));
        Assert.Empty(parsed.Errors);
        Assert.Equal(Forecast100Hash, DefinitionHash.Compute(parsed.Definition!));
        return Assert.IsType<PipelineDefinition>(PipelineDefinitionResolver.ParseStored(Forecast100Hash, DefinitionHash.CanonicalJson(parsed.Definition!)));
    }

    /// <summary>The 0.9.0 definition read back as the resolver reads a stored row (canonical JSON checked against its hash).</summary>
    private static PipelineDefinition Stored090()
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "forecast.0.9.0.pipeline.yaml"));
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        var stored = PipelineDefinitionResolver.ParseStored(Forecast090Hash, DefinitionHash.CanonicalJson(parsed.Definition!));
        return Assert.IsType<PipelineDefinition>(stored);
    }

    [Fact]
    public void FR519_each_converted_name_aliases_a_rule_of_its_kind_and_no_compiled_unit_registers_it()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);
        var rules = registry.RulesOf(ForecastingPack.PackId).Rules;

        Assert.Empty(registry.Errors.Select(e => e.Error.ToString()));
        Assert.Equal(ForecastingRules.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal), pack.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal));
        // FR-621 (1.1.0): every rule replaced a 0.9.0 name but the two data sources the snapshot and price computations read.
        Assert.Equal(
            ForecastingRules.All.Except([ForecastingRules.PolymarketMarket, ForecastingRules.PolymarketPrice]).Order(StringComparer.Ordinal),
            ForecastingRules.Aliases.Values.Order(StringComparer.Ordinal));
        foreach (var guard in new[] { ForecastingGuardNames.MarketOpen, ForecastingGuardNames.Spread, ForecastingGuardNames.NewsGrounding })
        {
            Assert.Equal(UserPackRuleType.Check, rules[ForecastingRules.Aliases[guard]].Type);
            Assert.DoesNotContain(guard, pack.Guards);
        }

        foreach (var handler in new[] { ForecastingHandlerNames.Combine, ForecastingHandlerNames.CalibrationStats, ForecastingHandlerNames.MarketSnapshot, ForecastingHandlerNames.MarketPrice })
        {
            Assert.Equal(UserPackRuleType.Compute, rules[ForecastingRules.Aliases[handler]].Type);
            Assert.DoesNotContain(handler, pack.Handlers);
        }

        Assert.Equal(UserPackRuleType.Fetch, rules[ForecastingRules.PolymarketMarket].Type);
        Assert.Equal(UserPackRuleType.Fetch, rules[ForecastingRules.PolymarketPrice].Type);
        Assert.Empty(pack.Guards);
        Assert.Equal([ForecastingHandlerNames.Resolve], pack.Handlers);
    }

    [Fact]
    public void FR518_FR621_forecast_and_forecast_calibration_have_new_versions_and_hashes()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(ForecastingPack.ForecastPipelineId, out var forecast));
        Assert.True(registry.TryGet(ForecastingPack.CalibrationPipelineId, out var calibration));

        Assert.Equal(3, forecast.Definition!.Version);
        Assert.Equal(1, Stored090().Version);
        Assert.NotEqual(Forecast090Hash, forecast.Hash);

        // FR-621 (1.1.0): calibration-stats is a computation, so forecast-calibration is version 2 with a new hash.
        Assert.Equal(2, calibration.Definition!.Version);
        Assert.NotEqual(Calibration100Hash, calibration.Hash);
    }

    [Fact]
    public void FR519_the_0_9_0_definition_is_runnable_only_through_the_aliases()
    {
        var registry = Registry();
        var stored = Stored090();

        Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, stored, ForecastingPack.PackId));
        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, ForecastingPack.PackId));
        Assert.Equal(
            [
                "guard:forecasting.market-open", "guard:forecasting.news-grounding", "guard:forecasting.spread", "handler:forecasting.combine",
                "handler:forecasting.market-price", "handler:forecasting.market-snapshot",
            ],
            PipelineDefinitionResolver.MissingNames(registry, stored).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR519_the_0_9_0_names_resolve_to_the_rules_version_2_names_and_the_compiled_units_keep_theirs()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(ForecastingPack.ForecastPipelineId, out var current));
        var v2 = current.Definition!.Stages.ToDictionary(s => s.Id);
        var aliased = registry.WithAliases(Stored090(), ForecastingPack.PackId).Stages.ToDictionary(s => s.Id);

        Assert.Equal(v2["snapshot"].Veto, aliased["snapshot"].Veto);
        Assert.Equal((v2["combine"].Handler, v2["combine"].HandlerInputs), (aliased["combine"].Handler, aliased["combine"].HandlerInputs));
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, ForecastingRules.Combine), aliased["combine"].Handler);
        Assert.Equal(v2["combine"].Aggregate, aliased["combine"].Aggregate);
        Assert.Equal(v2["news"].Validate, aliased["news"].Validate);
        // FR-621 (1.1.0): the snapshot and price handlers alias their computations; the resolve check stays a built-in.
        Assert.Equal(
            (v2["snapshot"].Handler, v2["price"].Handler, ForecastingHandlerNames.Resolve),
            (aliased["snapshot"].Handler, aliased["price"].Handler, aliased["resolve"].Handler));
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, ForecastingRules.MarketSnapshot), aliased["snapshot"].Handler);
        Assert.Null(aliased["snapshot"].HandlerInputs);
        Assert.Equal(("resolve", TimeSpan.FromDays(1), TimeSpan.FromDays(400)), Assert.Single(registry.WithAliases(Stored090(), ForecastingPack.PackId).FollowUps) is var f
            && FollowUpRules.Repeat(f) is { } r ? (f.Stage, r.Every, r.For) : default);
    }

    [Fact]
    public void FR519_a_converted_checks_findings_keep_the_0_9_0_name()
    {
        var aliases = Registry().AliasesOf(ForecastingPack.PackId);

        Assert.Equal(ForecastingGuardNames.MarketOpen, RuleAliases.Label(ForecastingRules.MarketOpen, aliases));
        Assert.Equal(ForecastingGuardNames.Spread, RuleAliases.Label(ForecastingRules.Spread, aliases));
    }

    [Fact]
    public void FR621_FR627_the_1_0_0_definition_is_runnable_through_the_aliases_and_validates_news_with_the_rule()
    {
        var registry = Registry();
        var stored = Stored100();
        Assert.True(registry.TryGet(ForecastingPack.ForecastPipelineId, out var current));

        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, ForecastingPack.PackId));
        Assert.Equal(
            ["guard:forecasting.news-grounding", "handler:forecasting.market-price", "handler:forecasting.market-snapshot"],
            PipelineDefinitionResolver.MissingNames(registry, stored).Where(n => !n.StartsWith("rule:", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        var aliased = registry.WithAliases(stored, ForecastingPack.PackId).Stages.ToDictionary(s => s.Id);
        Assert.Equal(current.Definition!.Stages.Single(s => s.Id == "news").Validate, aliased["news"].Validate);
        foreach (var stage in new[] { "snapshot", "price", "resolve" })
        {
            Assert.Equal(current.Definition.Stages.Single(s => s.Id == stage).Handler, aliased[stage].Handler);
        }

        Assert.Equal(ForecastingGuardNames.NewsGrounding, RuleAliases.Label(ForecastingRules.NewsGrounding, registry.AliasesOf(ForecastingPack.PackId)));
    }

    [Fact]
    public void FR621_FR627_the_1_0_0_calibration_definition_runs_the_calibration_stats_computation_through_the_alias()
    {
        var registry = Registry();
        var parsed = PipelineDefinitionLoader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "forecast-calibration.1.0.0.pipeline.yaml")));
        Assert.Empty(parsed.Errors);
        Assert.Equal(Calibration100Hash, DefinitionHash.Compute(parsed.Definition!));
        var stored = Assert.IsType<PipelineDefinition>(PipelineDefinitionResolver.ParseStored(Calibration100Hash, DefinitionHash.CanonicalJson(parsed.Definition!)));

        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, ForecastingPack.PackId));
        var stats = registry.WithAliases(stored, ForecastingPack.PackId).Stages.Single(s => s.Id == "stats");
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, ForecastingRules.CalibrationStats), stats.Handler);

        // The stage's own from_runs input (version 1) and the computation's runs input read the same runs.
        var stageRuns = Assert.Single(stored.Stages.Single(s => s.Id == "stats").FromRuns);
        var ruleRuns = ((ComputeRule)ForecastingRuleHarness.Rule(ForecastingRules.CalibrationStats)).Inputs!.Find("runs")!.FromRuns!;
        Assert.Equal(
            (stageRuns.Pipeline, stageRuns.Artifact, stageRuns.Window, stageRuns.Status, stageRuns.WithOutcomes, stageRuns.Statuses, stageRuns.Anchor, stageRuns.CurrentOnly),
            (ruleRuns.Pipeline, ruleRuns.Artifact, ruleRuns.Window, ruleRuns.Status, ruleRuns.WithOutcomes, ruleRuns.Statuses, ruleRuns.Anchor, ruleRuns.CurrentOnly));
    }
}
