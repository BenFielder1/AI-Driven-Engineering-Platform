using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121): the converted careers items are rules, each 0.9.0 name aliases the rule that replaced
/// it, and a run pinned to the 0.9.0 <c>job-application</c> definition (stored by its hash) is runnable through the aliases:
/// its old guard and handler names resolve to the same rule references version 2 names.
/// </summary>
public class CareersAliasTests
{
    /// <summary>The 0.9.0 (version 1) <c>job-application</c> definition's hash, as runs started on 0.9.0 pinned it.</summary>
    public const string JobApplication090Hash = "24c9d20b6341ff05f226ae932eb79532cd4369ec38c54b8f57ef167c4f59b585";

    private static PipelineRegistry Registry() => new([new CareersPack()], [], Array.Empty<JobHandlerRegistration>());

    /// <summary>The 0.9.0 definition read back as the resolver reads a stored row (canonical JSON checked against its hash).</summary>
    private static PipelineDefinition Stored090()
    {
        var yaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "job-application.0.9.0.pipeline.yaml"));
        var parsed = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(parsed.Errors);
        var stored = PipelineDefinitionResolver.ParseStored(JobApplication090Hash, DefinitionHash.CanonicalJson(parsed.Definition!));
        return Assert.IsType<PipelineDefinition>(stored);
    }

    [Fact]
    public void FR519_each_converted_name_aliases_a_rule_of_its_kind_and_no_compiled_unit_registers_it()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);
        var rules = registry.RulesOf(CareersPack.PackId).Rules;

        Assert.Equal(CareersRules.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal), pack.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal));
        Assert.Equal(CareersRules.All.Order(StringComparer.Ordinal), CareersRules.Aliases.Values.Order(StringComparer.Ordinal));
        // D-1.0.0-58: the evidence check stays compiled, so its 0.9.0 name is no alias.
        Assert.False(CareersRules.Aliases.ContainsKey(CareersGuardNames.FitEvidence));
        Assert.Contains(CareersGuardNames.FitEvidence, pack.Guards);
        foreach (var guard in new[] { CareersGuardNames.MasterCvValid, CareersGuardNames.FitThreshold })
        {
            Assert.Equal(UserPackRuleType.Check, rules[CareersRules.Aliases[guard]].Type);
            Assert.DoesNotContain(guard, pack.Guards);
        }

        foreach (var handler in new[] { CareersHandlerNames.FitScore, CareersHandlerNames.Track })
        {
            Assert.Equal(UserPackRuleType.Compute, rules[CareersRules.Aliases[handler]].Type);
            Assert.DoesNotContain(handler, pack.Handlers);
        }
    }

    [Fact]
    public void FR518_job_application_is_version_2_with_a_new_hash()
    {
        Assert.True(Registry().TryGet(CareersPack.ApplicationPipelineId, out var current));

        Assert.Equal(2, current.Definition!.Version);
        Assert.Equal(1, Stored090().Version);
        Assert.NotEqual(JobApplication090Hash, current.Hash);
    }

    [Fact]
    public void FR519_the_0_9_0_definition_is_runnable_only_through_the_aliases()
    {
        var registry = Registry();
        var stored = Stored090();

        Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, stored, CareersPack.PackId));
        Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, CareersPack.PackId));
        Assert.Equal(
            ["guard:careers.master-cv-valid", "guard:careers.fit-threshold", "handler:careers.fit-score", "handler:careers.track"],
            PipelineDefinitionResolver.MissingNames(registry, stored));
    }

    [Fact]
    public void FR519_the_0_9_0_names_resolve_to_the_rules_version_2_names()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(CareersPack.ApplicationPipelineId, out var current));
        var v2 = current.Definition!.Stages.ToDictionary(s => s.Id);
        var aliased = registry.WithAliases(Stored090(), CareersPack.PackId).Stages.ToDictionary(s => s.Id);

        Assert.Equal<StageRequirement>(v2["scout"].Requires, aliased["scout"].Requires);
        Assert.Equal(v2["scout"].Veto, aliased["scout"].Veto);
        Assert.Equal(v2["assess"].Validate, aliased["assess"].Validate);
        Assert.Equal((v2["score"].Handler, v2["score"].HandlerInputs), (aliased["score"].Handler, aliased["score"].HandlerInputs));
        Assert.Equal(v2["score"].Veto, aliased["score"].Veto);
        Assert.Equal(v2["tailor"].Validate, aliased["tailor"].Validate);
        Assert.Equal(v2["letter"].Validate, aliased["letter"].Validate);
        Assert.Equal(v2["render"].Handler, aliased["render"].Handler);
        Assert.Equal(v2["track"].Handler, aliased["track"].Handler);
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, CareersRules.Track), aliased["track"].Handler);
    }

    [Fact]
    public void FR519_a_converted_checks_findings_keep_the_0_9_0_name()
    {
        var aliases = Registry().AliasesOf(CareersPack.PackId);

        Assert.Equal(CareersGuardNames.FitThreshold, RuleAliases.Label(CareersRules.FitThreshold, aliases));
        Assert.Equal(CareersGuardNames.MasterCvValid, RuleAliases.Label(CareersRules.MasterCvValid, aliases));
        Assert.Equal("not-aliased", RuleAliases.Label("not-aliased", aliases));
    }
}
