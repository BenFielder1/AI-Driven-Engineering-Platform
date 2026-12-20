using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Markets.Tests;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121): the converted markets items are rules, each 0.9.0 name aliases the rule that replaced
/// it, and a run pinned to the 0.9.0 <c>market-research</c> definition (stored by its hash) is runnable through the aliases:
/// its old guard and handler names resolve to the same rule references version 2 names, and the units that stay compiled
/// (the price snapshot, case grounding, risk limits and the daily grade check) keep their names.
/// </summary>
public class MarketsAliasTests
{
    /// <summary>The 0.9.0 (version 1) <c>market-research</c> definition's hash, as runs started on 0.9.0 pinned it.</summary>
    public const string MarketResearch090Hash = "38199de2369e3669a9685af775ca0b9ab8ecb41b14e3d0fd56563f6ebc6dc5ee";

    /// <summary>The 1.0.0 (version 2) <c>market-research</c> definition's hash, as runs started on 1.0.0 pinned it.</summary>
    public const string MarketResearch100Hash = "5b359fa6244def9473c9257bc370021b49cd1d7bdb976090fe2dd68547273a10";

    private static PipelineRegistry Registry() => new([new MarketsPack()], [], Array.Empty<JobHandlerRegistration>());

    /// <summary>The 0.9.0 definition read back as the resolver reads a stored row (canonical JSON checked against its hash).</summary>
    private static PipelineDefinition Stored090()
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "market-research.0.9.0.pipeline.yaml"));
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        var stored = PipelineDefinitionResolver.ParseStored(MarketResearch090Hash, DefinitionHash.CanonicalJson(parsed.Definition!));
        return Assert.IsType<PipelineDefinition>(stored);
    }

    [Fact]
    public void FR519_each_converted_name_aliases_a_rule_of_its_kind_and_no_compiled_unit_registers_it()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);
        var rules = registry.RulesOf(MarketsPack.PackId).Rules;

        Assert.Empty(registry.Errors.Select(e => e.Error.ToString()));
        Assert.Equal(MarketsRules.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal), pack.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal));
        Assert.Equal(MarketsRules.All.Order(StringComparer.Ordinal), MarketsRules.Aliases.Values.Order(StringComparer.Ordinal));
        Assert.Equal(UserPackRuleType.Check, rules[MarketsRules.Aliases[MarketsGuardNames.Universe]].Type);
        Assert.Equal(UserPackRuleType.Compute, rules[MarketsRules.Aliases[MarketsHandlerNames.Record]].Type);
        Assert.DoesNotContain(MarketsGuardNames.Universe, pack.Guards);
        Assert.DoesNotContain(MarketsHandlerNames.Record, pack.Handlers);
        Assert.Equal(UserPackRuleType.Check, rules[MarketsRules.Aliases[MarketsGuardNames.RiskLimits]].Type);
        Assert.Equal([MarketsGuardNames.CaseGrounding], pack.Guards);
        Assert.Equal([MarketsHandlerNames.PriceSnapshot, MarketsHandlerNames.Grade], pack.Handlers);
    }

    [Fact]
    public void FR518_market_research_is_version_2_with_a_new_hash()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(MarketsPack.PipelineId, out var current));

        Assert.Equal(3, current.Definition!.Version);
        Assert.Equal(1, Stored090().Version);
        Assert.NotEqual(MarketResearch090Hash, current.Hash);
    }

    [Fact]
    public void FR519_the_0_9_0_definition_is_runnable_only_through_the_aliases()
    {
        var registry = Registry();
        var stored = Stored090();

        Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, stored, MarketsPack.PackId));
        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, MarketsPack.PackId));
        Assert.Equal(["guard:markets.universe", "guard:markets.risk-limits", "handler:markets.record"], PipelineDefinitionResolver.MissingNames(registry, stored));
    }

    [Fact]
    public void FR519_the_0_9_0_names_resolve_to_the_rules_version_2_names_and_the_compiled_units_keep_theirs()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(MarketsPack.PipelineId, out var current));
        var v2 = current.Definition!.AllStages.ToDictionary(s => s.Id);
        var aliased = registry.WithAliases(Stored090(), MarketsPack.PackId);
        var stages = aliased.AllStages.ToDictionary(s => s.Id);

        Assert.Equal(v2["snapshot"].Veto, stages["snapshot"].Veto);
        Assert.Equal((v2["record"].Handler, v2["record"].HandlerInputs), (stages["record"].Handler, stages["record"].HandlerInputs));
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, MarketsRules.Record), stages["record"].Handler);
        Assert.All(["scan", "bull", "bear", "bull_rebut", "bear_rebut", "propose"], id => Assert.Equal(v2[id].Validate, stages[id].Validate));
        Assert.Equal(
            (MarketsHandlerNames.PriceSnapshot, MarketsHandlerNames.Grade),
            (stages["snapshot"].Handler, stages["grade"].Handler));
        Assert.Equal(
            [("grade", TimeSpan.FromDays(1), TimeSpan.FromDays(45))],
            aliased.FollowUps.Select(f => (f.Stage, FollowUpRules.Repeat(f))).Where(f => f.Item2 is not null).Select(f => (f.Stage, f.Item2!.Every, f.Item2.For)));
    }

    [Fact]
    public void FR519_a_converted_checks_findings_keep_the_0_9_0_name()
    {
        Assert.Equal(MarketsGuardNames.Universe, RuleAliases.Label(MarketsRules.Universe, Registry().AliasesOf(MarketsPack.PackId)));
    }

    [Fact]
    public void FR621_FR627_the_1_0_0_definition_is_runnable_through_the_aliases_and_checks_the_risk_limits_with_the_rule()
    {
        var registry = Registry();
        var parsed = PipelineDefinitionLoader.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "market-research.1.0.0.pipeline.yaml")));
        Assert.Empty(parsed.Errors);
        Assert.Equal(MarketResearch100Hash, DefinitionHash.Compute(parsed.Definition!));
        var stored = Assert.IsType<PipelineDefinition>(PipelineDefinitionResolver.ParseStored(MarketResearch100Hash, DefinitionHash.CanonicalJson(parsed.Definition!)));
        Assert.True(registry.TryGet(MarketsPack.PipelineId, out var current));

        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, MarketsPack.PackId));
        Assert.Equal(
            current.Definition!.Stages.Single(s => s.Id == "propose").Validate,
            registry.WithAliases(stored, MarketsPack.PackId).Stages.Single(s => s.Id == "propose").Validate);
    }
}
