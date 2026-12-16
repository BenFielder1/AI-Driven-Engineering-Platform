using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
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
        Assert.Equal(ForecastingRules.All.Order(StringComparer.Ordinal), ForecastingRules.Aliases.Values.Order(StringComparer.Ordinal));
        foreach (var guard in new[] { ForecastingGuardNames.MarketOpen, ForecastingGuardNames.Spread })
        {
            Assert.Equal(UserPackRuleType.Check, rules[ForecastingRules.Aliases[guard]].Type);
            Assert.DoesNotContain(guard, pack.Guards);
        }

        Assert.Equal(UserPackRuleType.Compute, rules[ForecastingRules.Aliases[ForecastingHandlerNames.Combine]].Type);
        Assert.DoesNotContain(ForecastingHandlerNames.Combine, pack.Handlers);
        Assert.Equal([ForecastingGuardNames.NewsGrounding], pack.Guards);
        Assert.Equal(
            [ForecastingHandlerNames.MarketSnapshot, ForecastingHandlerNames.MarketPrice, ForecastingHandlerNames.Resolve, ForecastingHandlerNames.CalibrationStats],
            pack.Handlers);
    }

    [Fact]
    public void FR518_forecast_is_version_2_with_a_new_hash_and_forecast_calibration_is_unchanged()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(ForecastingPack.ForecastPipelineId, out var forecast));
        Assert.True(registry.TryGet(ForecastingPack.CalibrationPipelineId, out var calibration));

        Assert.Equal(2, forecast.Definition!.Version);
        Assert.Equal(1, Stored090().Version);
        Assert.NotEqual(Forecast090Hash, forecast.Hash);

        // calibration-stats stays compiled (ForecastingRules), so forecast-calibration has nothing converted.
        Assert.Equal(1, calibration.Definition!.Version);
        Assert.Equal("6dbc16cfaa8e0a68a3522696b408b0fffb4f175e0588649ebe3e8764d81bcbd0", calibration.Hash);
    }

    [Fact]
    public void FR519_the_0_9_0_definition_is_runnable_only_through_the_aliases()
    {
        var registry = Registry();
        var stored = Stored090();

        Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, stored, ForecastingPack.PackId));
        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, ForecastingPack.PackId));
        Assert.Equal(
            ["guard:forecasting.market-open", "guard:forecasting.spread", "handler:forecasting.combine"],
            PipelineDefinitionResolver.MissingNames(registry, stored));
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
        Assert.Equal(
            (ForecastingHandlerNames.MarketSnapshot, ForecastingHandlerNames.MarketPrice, ForecastingHandlerNames.Resolve),
            (aliased["snapshot"].Handler, aliased["price"].Handler, aliased["resolve"].Handler));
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
}
