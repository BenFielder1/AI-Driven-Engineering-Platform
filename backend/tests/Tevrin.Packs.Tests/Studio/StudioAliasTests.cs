using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121) and FR-621, FR-627 (1.1.0, §4.130): the converted studio guards and handler are rules,
/// each 0.9.0 or 1.0.0 name aliases the rule that replaced it, and runs pinned to the 0.9.0 and 1.0.0
/// <c>content-studio</c> definitions (stored by their hashes) are runnable through the aliases: their old names resolve
/// to the same rule references version 3 names.
/// </summary>
public class StudioAliasTests
{
    /// <summary>The 0.9.0 (version 1) <c>content-studio</c> definition's hash, as runs started on 0.9.0 pinned it.</summary>
    public const string ContentStudio090Hash = "924480f455eb8994c43e403f7a8a81400a934bc2583358d4af078167b76da188";

    /// <summary>The 1.0.0 (version 2) <c>content-studio</c> definition's hash, as runs started on 1.0.0 pinned it.</summary>
    public const string ContentStudio100Hash = "bc3244d569fb211ef36107443f8728cbcd25dd6650b6ea2e81e03ce57511c57d";

    private static PipelineRegistry Registry() => new([new StudioPack()], [], Array.Empty<JobHandlerRegistration>());

    /// <summary>A fixture definition read back as the resolver reads a stored row (canonical JSON checked against its hash).</summary>
    private static PipelineDefinition Stored(string file, string hash)
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        Assert.Equal(hash, DefinitionHash.Compute(parsed.Definition!));
        var stored = PipelineDefinitionResolver.ParseStored(hash, DefinitionHash.CanonicalJson(parsed.Definition!));
        return Assert.IsType<PipelineDefinition>(stored);
    }

    private static PipelineDefinition Stored090() => Stored("content-studio.0.9.0.pipeline.yaml", ContentStudio090Hash);

    private static PipelineDefinition Stored100() => Stored("content-studio.1.0.0.pipeline.yaml", ContentStudio100Hash);

    [Fact]
    public void FR519_FR621_each_converted_name_aliases_a_rule_and_no_compiled_unit_registers_it()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);
        var rules = registry.RulesOf(StudioPack.PackId).Rules;

        Assert.Equal(StudioRules.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal), pack.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal));
        Assert.Equal(StudioRules.All.Order(StringComparer.Ordinal), StudioRules.Aliases.Values.Order(StringComparer.Ordinal));
        foreach (var guard in new[]
        {
            StudioGuardNames.BriefLimits, StudioGuardNames.RepeatTopic, StudioGuardNames.ResearchGrounding, StudioGuardNames.ScriptTraceability,
            StudioGuardNames.PackageRules,
        })
        {
            Assert.Equal(UserPackRuleType.Check, rules[StudioRules.Aliases[guard]].Type);
        }

        Assert.Equal(UserPackRuleType.Render, rules[StudioRules.Aliases[StudioHandlerNames.Render]].Type);
        Assert.Empty(pack.Guards);
        Assert.Empty(pack.Handlers);
    }

    [Fact]
    public void FR621_content_studio_is_version_3_with_a_new_hash()
    {
        Assert.True(Registry().TryGet(StudioPack.PipelineId, out var current));

        Assert.Equal(3, current.Definition!.Version);
        Assert.Equal(2, Stored100().Version);
        Assert.Equal(1, Stored090().Version);
        Assert.DoesNotContain(current.Hash, new[] { ContentStudio090Hash, ContentStudio100Hash });
    }

    [Fact]
    public void FR627_the_0_9_0_and_1_0_0_definitions_are_runnable_only_through_the_aliases()
    {
        var registry = Registry();
        string[] old = ["guard:studio.repeat-topic", "guard:studio.research-grounding", "guard:studio.script-traceability", "guard:studio.package-rules", "handler:studio.render"];

        foreach (var stored in new[] { Stored090(), Stored100() })
        {
            Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, stored, StudioPack.PackId));
            Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, StudioPack.PackId));
            Assert.Subset(PipelineDefinitionResolver.MissingNames(registry, stored).ToHashSet(StringComparer.Ordinal), old.ToHashSet(StringComparer.Ordinal));
        }

        Assert.Contains("guard:studio.brief-limits", PipelineDefinitionResolver.MissingNames(registry, Stored090()));
    }

    [Fact]
    public void FR627_the_old_names_resolve_to_the_rules_version_3_names()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(StudioPack.PipelineId, out var current));
        var v3 = current.Definition!.Stages.ToDictionary(s => s.Id);

        foreach (var stored in new[] { Stored090(), Stored100() })
        {
            var aliased = registry.WithAliases(stored, StudioPack.PackId).Stages.ToDictionary(s => s.Id);

            Assert.Equal<StageRequirement>(v3["scout"].Requires, aliased["scout"].Requires);
            Assert.Equal(v3["scout"].Veto, aliased["scout"].Veto);
            Assert.Equal(v3["research"].Validate, aliased["research"].Validate);
            Assert.Equal(v3["write"].Validate, aliased["write"].Validate);
            Assert.Equal(v3["package"].Validate, aliased["package"].Validate);
            Assert.Equal(v3["render"].Handler, aliased["render"].Handler);
            Assert.Equal(new RuleRequirement(StudioRules.BriefLimits), aliased["scout"].Requires[1]);
        }
    }

    [Fact]
    public void FR519_FR627_a_converted_checks_findings_keep_the_old_name()
    {
        var aliases = Registry().AliasesOf(StudioPack.PackId);

        Assert.Equal(StudioGuardNames.BriefLimits, RuleAliases.Label(StudioRules.BriefLimits, aliases));
        Assert.Equal(StudioGuardNames.RepeatTopic, RuleAliases.Label(StudioRules.RepeatTopic, aliases));
        Assert.Equal(StudioGuardNames.ScriptTraceability, RuleAliases.Label(StudioRules.ScriptTraceability, aliases));
    }
}
