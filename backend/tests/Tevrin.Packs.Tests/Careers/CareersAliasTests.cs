using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>
/// FR-518, FR-519 (1.0.0, §4.121) and FR-621, FR-627 (1.1.0, §4.130): the converted careers items are rules, each 0.9.0
/// or 1.0.0 name aliases the rule that replaced it, and runs pinned to the 0.9.0 or 1.0.0 <c>job-application</c> and
/// 1.0.0 <c>job-digest</c> definitions (stored by their hashes) are runnable through the aliases: their old guard and
/// handler names resolve to the same rule references the current versions name.
/// </summary>
public class CareersAliasTests
{
    /// <summary>The 0.9.0 (version 1) <c>job-application</c> definition's hash, as runs started on 0.9.0 pinned it.</summary>
    public const string JobApplication090Hash = "24c9d20b6341ff05f226ae932eb79532cd4369ec38c54b8f57ef167c4f59b585";

    /// <summary>The 1.0.0 (version 2) <c>job-application</c> definition's hash, as runs started on 1.0.0 pinned it.</summary>
    public const string JobApplication100Hash = "91ccd9a80dfc3ba6548d19b70fc0ea96e6997a10e84bb5806b3b51d637c840f1";

    /// <summary>The 1.0.0 (version 1, as in 0.9.0) <c>job-digest</c> definition's hash.</summary>
    public const string JobDigest100Hash = "10abccfb2b49e6b57b2df63512c86788bc4363721aab4bceaa8b9565c6d733d5";

    private static PipelineRegistry Registry() => new([new CareersPack()], [], Array.Empty<JobHandlerRegistration>());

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

    private static PipelineDefinition Stored090() => Stored("job-application.0.9.0.pipeline.yaml", JobApplication090Hash);

    private static PipelineDefinition Stored100() => Stored("job-application.1.0.0.pipeline.yaml", JobApplication100Hash);

    private static PipelineDefinition StoredDigest100() => Stored("job-digest.1.0.0.pipeline.yaml", JobDigest100Hash);

    [Fact]
    public void FR519_FR621_each_converted_name_aliases_a_rule_of_its_kind_and_no_compiled_unit_registers_it()
    {
        var registry = Registry();
        var pack = Assert.Single(registry.Packs);
        var rules = registry.RulesOf(CareersPack.PackId).Rules;

        Assert.Equal(CareersRules.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal), pack.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal));
        Assert.Equal(CareersRules.All.Order(StringComparer.Ordinal), CareersRules.Aliases.Values.Order(StringComparer.Ordinal));
        Assert.Empty(pack.Guards);
        Assert.Empty(pack.Handlers);
        foreach (var guard in new[]
        {
            CareersGuardNames.MasterCvValid, CareersGuardNames.FitThreshold, CareersGuardNames.DuplicatePosting, CareersGuardNames.FitEvidence,
            CareersGuardNames.CvTraceability, CareersGuardNames.LetterTraceability,
        })
        {
            Assert.Equal(UserPackRuleType.Check, rules[CareersRules.Aliases[guard]].Type);
        }

        foreach (var handler in new[] { CareersHandlerNames.FitScore, CareersHandlerNames.Track, CareersHandlerNames.DigestStats })
        {
            Assert.Equal(UserPackRuleType.Compute, rules[CareersRules.Aliases[handler]].Type);
        }

        Assert.Equal(UserPackRuleType.Render, rules[CareersRules.Aliases[CareersHandlerNames.RenderApplication]].Type);
    }

    [Fact]
    public void FR621_job_application_is_version_3_and_job_digest_version_2_with_new_hashes()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(CareersPack.ApplicationPipelineId, out var application));
        Assert.True(registry.TryGet(CareersPack.DigestPipelineId, out var digest));

        Assert.Equal(3, application.Definition!.Version);
        Assert.Equal(2, Stored100().Version);
        Assert.Equal(1, Stored090().Version);
        Assert.DoesNotContain(application.Hash, new[] { JobApplication090Hash, JobApplication100Hash });
        Assert.Equal(2, digest.Definition!.Version);
        Assert.Equal(1, StoredDigest100().Version);
        Assert.NotEqual(JobDigest100Hash, digest.Hash);
    }

    [Fact]
    public void FR627_the_0_9_0_and_1_0_0_definitions_are_runnable_only_through_the_aliases()
    {
        var registry = Registry();

        foreach (var (stored, names) in new[]
        {
            (Stored090(), new[]
            {
                "guard:careers.duplicate-posting", "guard:careers.master-cv-valid", "guard:careers.fit-evidence", "guard:careers.fit-threshold",
                "guard:careers.cv-traceability", "guard:careers.letter-traceability", "handler:careers.fit-score", "handler:careers.render-application",
                "handler:careers.track",
            }),
            (Stored100(), new[]
            {
                "guard:careers.duplicate-posting", "guard:careers.fit-evidence", "guard:careers.cv-traceability", "guard:careers.letter-traceability",
                "handler:careers.render-application",
            }),
            (StoredDigest100(), new[] { "handler:careers.digest-stats" }),
        })
        {
            Assert.Empty(PipelineDefinitionResolver.MissingNames(registry, stored, CareersPack.PackId));
            Assert.True(PipelineDefinitionResolver.IsRunnable(registry, stored, CareersPack.PackId));
            // Without the pack's aliases (and rules) the old names don't resolve.
            Assert.Subset(PipelineDefinitionResolver.MissingNames(registry, stored).ToHashSet(StringComparer.Ordinal), names.ToHashSet(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void FR627_the_old_names_resolve_to_the_rules_version_3_names()
    {
        var registry = Registry();
        Assert.True(registry.TryGet(CareersPack.ApplicationPipelineId, out var current));
        var v3 = current.Definition!.Stages.ToDictionary(s => s.Id);

        foreach (var stored in new[] { Stored090(), Stored100() })
        {
            var aliased = registry.WithAliases(stored, CareersPack.PackId).Stages.ToDictionary(s => s.Id);

            Assert.Equal<StageRequirement>(v3["scout"].Requires, aliased["scout"].Requires);
            Assert.Equal(v3["scout"].Veto, aliased["scout"].Veto);
            Assert.Equal(v3["assess"].Validate, aliased["assess"].Validate);
            Assert.Equal((v3["score"].Handler, v3["score"].HandlerInputs), (aliased["score"].Handler, aliased["score"].HandlerInputs));
            Assert.Equal(v3["score"].Veto, aliased["score"].Veto);
            Assert.Equal(v3["tailor"].Validate, aliased["tailor"].Validate);
            Assert.Equal(v3["letter"].Validate, aliased["letter"].Validate);
            Assert.Equal(v3["render"].Handler, aliased["render"].Handler);
            Assert.Equal(v3["track"].Handler, aliased["track"].Handler);
        }

        Assert.True(registry.TryGet(CareersPack.DigestPipelineId, out var digest));
        Assert.Equal(digest.Definition!.Stages[0].Handler, registry.WithAliases(StoredDigest100(), CareersPack.PackId).Stages[0].Handler);
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, CareersRules.DigestStats), digest.Definition.Stages[0].Handler);
    }

    [Fact]
    public void FR519_FR627_a_converted_checks_findings_keep_the_old_name()
    {
        var aliases = Registry().AliasesOf(CareersPack.PackId);

        Assert.Equal(CareersGuardNames.FitThreshold, RuleAliases.Label(CareersRules.FitThreshold, aliases));
        Assert.Equal(CareersGuardNames.MasterCvValid, RuleAliases.Label(CareersRules.MasterCvValid, aliases));
        Assert.Equal(CareersGuardNames.CvTraceability, RuleAliases.Label(CareersRules.CvTraceability, aliases));
        Assert.Equal(CareersGuardNames.DuplicatePosting, RuleAliases.Label(CareersRules.DuplicatePosting, aliases));
        Assert.Equal("not-aliased", RuleAliases.Label("not-aliased", aliases));
    }
}
