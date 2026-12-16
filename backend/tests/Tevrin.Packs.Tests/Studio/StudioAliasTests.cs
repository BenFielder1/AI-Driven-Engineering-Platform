using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121): the converted studio guard (brief limits) is a rule, its 0.9.0 name aliases that rule,
/// and a run pinned to the 0.9.0 <c>content-studio</c> definition (stored by its hash) is runnable through the alias: its
/// old guard name resolves to the same rule reference version 2 names.
/// </summary>
public class StudioAliasTests
{
    /// <summary>The 0.9.0 (version 1) <c>content-studio</c> definition's hash, as runs started on 0.9.0 pinned it.</summary>
    public const string ContentStudio090Hash = "924480f455eb8994c43e403f7a8a81400a934bc2583358d4af078167b76da188";

    private static PipelineRegistry Registry() => new([new StudioPack()], [], Array.Empty<JobHandlerRegistration>());

    /// <summary>The 0.9.0 definition read back as the resolver reads a stored row (canonical JSON checked against its hash).</summary>
    private static PipelineDefinition Stored090()
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "content-studio.0.9.0.pipeline.yaml"));
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        Assert.Equal(ContentStudio090Hash, DefinitionHash.Compute(parsed.Definition!));
        var stored = PipelineDefinitionResolver.ParseStored(ContentStudio090Hash, DefinitionHash.CanonicalJson(parsed.Definition!));
        return Assert.IsType<PipelineDefinition>(stored);
    }

    [Fact]
    public void FR519_each_converted_name_aliases_a_check_rule_and_no_compiled_guard_registers_it()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);
        var rules = registry.RulesOf(StudioPack.PackId).Rules;

        Assert.Equal(StudioRules.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal), pack.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal));
        Assert.Equal(StudioRules.All.Order(StringComparer.Ordinal), StudioRules.Aliases.Values.Order(StringComparer.Ordinal));
        foreach (var guard in new[] { StudioGuardNames.BriefLimits })
        {
            Assert.Equal(UserPackRuleType.Check, rules[StudioRules.Aliases[guard]].Type);
            Assert.DoesNotContain(guard, pack.Guards);
        }

        // §4.121: the repeat veto, research grounding, script traceability, package rules and the render stay compiled.
        Assert.Equal(
            [StudioGuardNames.PackageRules, StudioGuardNames.RepeatTopic, StudioGuardNames.ResearchGrounding, StudioGuardNames.ScriptTraceability],
            pack.Guards.Order(StringComparer.Ordinal));
        Assert.Equal([StudioHandlerNames.Render], pack.Handlers);
    }

    [Fact]
    public void FR518_content_studio_is_version_2_with_a_new_hash()
    {
        Assert.True(Registry().TryGet(StudioPack.PipelineId, out var current));

        Assert.Equal(2, current.Definition!.Version);
        Assert.Equal(1, Stored090().Version);
        Assert.NotEqual(ContentStudio090Hash, current.Hash);
    }

    [Fact]
    public void FR519_the_0_9_0_definition_is_runnable_only_through_the_aliases()
    {
        var registry = Registry();
        var stored = Stored090();

        Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, stored, StudioPack.PackId));
        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, StudioPack.PackId));
        Assert.Equal(
            ["guard:studio.brief-limits"],
            PipelineDefinitionResolver.MissingNames(registry, stored));
    }

    [Fact]
    public void FR519_the_0_9_0_names_resolve_to_the_rules_version_2_names()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(StudioPack.PipelineId, out var current));
        var v2 = current.Definition!.Stages.ToDictionary(s => s.Id);
        var aliased = registry.WithAliases(Stored090(), StudioPack.PackId).Stages.ToDictionary(s => s.Id);

        Assert.Equal<StageRequirement>(v2["scout"].Requires, aliased["scout"].Requires);
        Assert.Equal(v2["scout"].Veto, aliased["scout"].Veto);
        Assert.Equal(v2["research"].Validate, aliased["research"].Validate);
        Assert.Equal(v2["write"].Validate, aliased["write"].Validate);
        Assert.Equal(v2["package"].Validate, aliased["package"].Validate);
        Assert.Equal(v2["render"].Handler, aliased["render"].Handler);
        Assert.Equal(new RuleRequirement(StudioRules.BriefLimits), aliased["scout"].Requires[1]);
    }

    [Fact]
    public void FR519_a_converted_checks_findings_keep_the_0_9_0_name()
    {
        var aliases = Registry().AliasesOf(StudioPack.PackId);

        Assert.Equal(StudioGuardNames.BriefLimits, RuleAliases.Label(StudioRules.BriefLimits, aliases));
    }
}
