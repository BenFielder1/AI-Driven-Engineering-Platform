using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-519 (1.0.0, §4.121): an official pack aliases each retired guard or handler name to the rule that replaced it, so a
/// run pinned to a stored definition that names the old guard or handler resolves through the alias and runs the rule with
/// the rule's declared inputs. The stored fixture names an old requires, validate and veto guard, an old handler (with its
/// handler inputs) and an old handler again on a follow-up stage.
/// </summary>
public class RuleAliasTests
{
    private const string PackId = "aliased";

    private const string Ready = """
        key: ready
        type: check
        inputs:
          notes: { artifact: notes, optional: true }
        checks:
          - kind: require
            that: notes != null
            message: no notes
        """;

    private const string Total = """
        key: total
        type: compute
        inputs:
          notes: { artifact: notes }
        output:
          format: compact
          value: '{"count": size(notes.items)}'
        """;

    /// <summary>The definition as stored before the conversion: old guard and handler names.</summary>
    private const string Stored = """
        pipeline: aliased
        version: 1
        title: Aliased
        trigger: { kind: manual }
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [draft]
        artifacts:
          notes:   { title: Notes, format: json, approval: auto_lock, cascade: none, input: true }
          draft:   { title: Draft, format: json, approval: auto_lock, cascade: downstream }
          tally:   { title: Tally, format: json, approval: auto_lock, cascade: downstream }
          recount: { title: Recount, format: json, approval: auto_lock, cascade: downstream }
        statuses:
          drafting: { generic: active }
          tallying: { generic: active }
          recounting: { generic: active }
        stages:
          - id: draft
            title: Draft
            status: drafting
            agent: { key: writer, prompt: aliased.write }
            inputs: [notes]
            output: draft
            requires:
              - { input: notes }
              - { guard: aliased.ready }
            validate:
              - { guard: aliased.ready }
            veto:
              - { guard: aliased.ready }
            on_veto: { end: vetoed }
          - id: tally
            title: Tally
            status: tallying
            handler: aliased.total
            inputs: [notes]
            output: tally
          - id: recount
            title: Recount
            status: recounting
            handler: aliased.total
            inputs: [notes]
            output: recount
        """;

    /// <summary>Every other slot an old name can sit in (parsed only: the shapes, not a runnable pipeline).</summary>
    private const string EverySlot = """
        pipeline: aliased
        version: 1
        title: Aliased
        trigger: { kind: manual }
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [review]
        artifacts:
          notes: { title: Notes, format: json, approval: auto_lock, cascade: none, input: true }
        statuses:
          working: { generic: active }
        stages:
          - id: review
            title: Review
            status: working
            agent: { key: writer, prompt: aliased.write }
            output: notes
            agents:
              - { key: checker, job_type: aliased.check, prompt: aliased.write, validate: [ { guard: aliased.ready } ] }
            handlers: [aliased.total, aliased.other]
            loop: { to: review, on: again, max_iterations: 2, requires: [ { guard: aliased.ready } ] }
          - id: fan
            title: Fan
            status: working
            output: notes
            map: { over: notes.items, handler: aliased.total, max_parallel: 2, max_items: 10, on_item_failure: skip, max_failed: 1 }
            reduce: { handler: aliased.total }
          - id: combine
            title: Combine
            status: working
            agent: { key: combiner, prompt: aliased.write }
            output: notes
            aggregate: { from: notes, disagreement: { guard: aliased.ready } }
          - id: debate
            title: Debate
            status: working
            output: notes
            agents:
              - { key: host, job_type: aliased.host, prompt: aliased.write }
              - { key: guest, job_type: aliased.guest, prompt: aliased.write }
            conversation:
              participants:
                - { agent: host, role: host }
                - { agent: guest, role: guest }
              opener: host
              max_turns: 4
              stop: { guard: aliased.ready }
          - id: branches
            title: Branches
            status: working
            parallel:
              id: branches
              join: all
              on_branch_failure: fail
              branches:
                - - id: left
                    title: Left
                    status: working
                    handler: aliased.total
                    output: notes
                    requires: [ { guard: aliased.ready } ]
        """;

    private static PipelineRegistry Registry(bool withAliases = true) =>
        new([new AliasPack(withAliases)], [], Array.Empty<JobHandlerRegistration>());

    private static PipelineDefinition Parse()
    {
        var parsed = PipelineDefinitionLoader.Parse(Stored);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    [Fact]
    public void FR519_aliased_guard_and_handler_names_resolve_to_the_rules()
    {
        var aliased = Registry().WithAliases(Parse(), PackId).Stages.ToDictionary(s => s.Id);

        Assert.Equal([new InputRequirement("notes"), new RuleRequirement("ready")], aliased["draft"].Requires);
        Assert.Equal([new StageValidation(null) { Rule = "ready" }], aliased["draft"].Validate);
        Assert.Equal([new VetoDefinition(null, null) { Rule = "ready" }], aliased["draft"].Veto);
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, "total"), aliased["tally"].Handler);
        Assert.Null(aliased["tally"].HandlerInputs);
        Assert.Equal(RuleHandlers.Name(UserPackRuleType.Compute, "total"), aliased["recount"].Handler);
    }

    [Fact]
    public void FR519_every_guard_and_handler_slot_is_rewritten()
    {
        var parsed = PipelineDefinitionLoader.Parse(EverySlot);
        Assert.Empty(parsed.Errors);
        var stages = Registry().WithAliases(parsed.Definition!, PackId).Stages.ToDictionary(s => s.Id);
        var total = RuleHandlers.Name(UserPackRuleType.Compute, "total");

        Assert.Equal([new StageValidation(null) { Rule = "ready" }], stages["review"].Agents.Single(a => a.Key == "checker").Validate);
        Assert.Equal([total, "aliased.other"], stages["review"].Handlers);
        Assert.Equal([new RuleRequirement("ready")], stages["review"].Loop!.Requires);
        Assert.Equal(total, stages["fan"].Map!.Handler);
        Assert.Null(stages["fan"].Map!.HandlerInputs);
        Assert.Equal(total, stages["fan"].Reduce!.Handler);
        Assert.Null(stages["fan"].Reduce!.HandlerInputs);
        Assert.Equal(("ready", (string?)null), (stages["combine"].Aggregate!.DisagreementRule, stages["combine"].Aggregate!.DisagreementGuard));
        Assert.Equal(new ConversationStop(null, null) { Rule = "ready" }, stages["debate"].Conversation!.Stop);
        var left = Assert.Single(Assert.Single(stages["branches"].Parallel!.Branches));
        Assert.Equal(total, left.Handler);
        Assert.Equal([new RuleRequirement("ready")], left.Requires);
        Assert.Equal(["handler:aliased.other"], PipelineDefinitionResolver.MissingNames(Registry(), parsed.Definition!, PackId));
    }

    [Fact]
    public void FR519_an_alias_to_a_rule_the_pack_lacks_or_a_name_still_compiled_fails_the_registry()
    {
        var registry = new PipelineRegistry([new BadAliasPack()], [], Array.Empty<JobHandlerRegistration>());

        Assert.False(registry.IsValid);
        var errors = Assert.Single(registry.Definitions, d => d.Name == PipelineRegistry.AliasesSource).Errors;
        Assert.Equal(
            [("aliases.aliased.gone", DefinitionErrorCodes.Parse), ("aliases.aliased.ready", DefinitionErrorCodes.DuplicateId)],
            errors.Select(e => (e.Path, e.Code)));
    }

    [Fact]
    public void FR519_the_stored_definition_is_runnable_only_with_the_aliases()
    {
        var definition = Parse();

        Assert.Empty(PipelineDefinitionResolver.MissingNames(Registry(), definition, PackId));
        Assert.True(PipelineDefinitionResolver.IsRunnable(Registry(), definition, PackId));
        Assert.Equal(["guard:aliased.ready", "handler:aliased.total"], PipelineDefinitionResolver.MissingNames(Registry(withAliases: false), definition, PackId));
        Assert.False(PipelineDefinitionResolver.IsRunnable(Registry(withAliases: false), definition, PackId));
    }

    [Fact]
    public void FR519_a_definition_with_no_aliased_name_is_returned_unchanged()
    {
        var definition = Parse();

        Assert.Same(definition, Registry(withAliases: false).WithAliases(definition, PackId));
        Assert.Same(definition, Registry().WithAliases(definition, null));
    }

    [Fact]
    public void FR519_an_alias_to_a_rule_of_the_wrong_kind_stays_missing()
    {
        var registry = new PipelineRegistry([new AliasPack(true, swapped: true)], [], Array.Empty<JobHandlerRegistration>());

        Assert.Equal(["guard:aliased.ready", "handler:aliased.total"], PipelineDefinitionResolver.MissingNames(registry, Parse(), PackId));
    }

    [Fact]
    public void FR519_an_aliased_rules_findings_are_labelled_with_the_old_name()
    {
        var aliases = Registry().AliasesOf(PackId);

        Assert.Equal("aliased.ready", RuleAliases.Label("ready", aliases));
        Assert.Equal("other", RuleAliases.Label("other", aliases));
    }

    [Fact]
    public void FR519_a_name_aliased_to_two_rules_is_refused()
    {
        var registration = new PackRegistration(PackId);
        registration.AddAlias("aliased.ready", "ready");
        registration.AddAlias("aliased.ready", "ready");

        Assert.Throws<ArgumentException>(() => registration.AddAlias("aliased.ready", "total"));
        Assert.Equal("ready", registration.Aliases["aliased.ready"]);
    }

    /// <summary>A pack aliasing a rule it doesn't register, and an old name it still registers as a guard.</summary>
    private sealed class BadAliasPack : IPipelinePack
    {
        public string Id => PackId;

        public void Register(IPackRegistry registry)
        {
            registry.AddRule("ready.rule.yaml", Ready);
            registry.AddGuard("aliased.ready");
            registry.AddAlias("aliased.ready", "ready");
            registry.AddAlias("aliased.gone", "gone");
        }
    }

    /// <summary>A pack with the two rules and, optionally, the aliases from the old names (swapped: each to the wrong kind).</summary>
    private sealed class AliasPack(bool withAliases, bool swapped = false) : IPipelinePack
    {
        public string Id => PackId;

        public void Register(IPackRegistry registry)
        {
            registry.AddRule("ready.rule.yaml", Ready);
            registry.AddRule("total.rule.yaml", Total);
            if (withAliases)
            {
                registry.AddAlias("aliased.ready", swapped ? "total" : "ready");
                registry.AddAlias("aliased.total", swapped ? "ready" : "total");
            }
        }
    }
}
