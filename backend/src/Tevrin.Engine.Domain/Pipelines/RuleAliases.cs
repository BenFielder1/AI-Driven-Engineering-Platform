using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-519 (1.0.0, §4.121 "Aliases"): an official pack's aliases from each guard or handler name it converted to the rule that
/// replaced it (<c>careers.fit-score → fit-score</c>). A run pinned to a definition written before the conversion names the
/// old names; <see cref="Apply"/> rewrites them as the rule references the converted definition would hold, so the run is
/// runnable (not <c>DEFINITION_UNAVAILABLE</c>), runs the rule with the inputs the rule declares, and its follow-ups finish
/// under the rule. Pure: the definition's hash is the stored one and isn't recomputed.
/// </summary>
public static class RuleAliases
{
    /// <summary>
    /// <paramref name="definition"/> with every aliased name rewritten: a guard (<c>requires</c>, <c>validate</c>, the
    /// bindings' <c>validate</c>, <c>loop.requires</c>, <c>veto</c>, <c>conversation.stop</c>, <c>aggregate.disagreement</c>)
    /// whose alias names a <c>check</c> rule becomes <c>{ rule: &lt;key&gt; }</c>; a handler (the stage's, its
    /// <c>handlers:</c>, <c>map</c> and <c>reduce</c>) whose alias names a <c>compute</c> or <c>fetch</c> rule becomes
    /// <c>compute: &lt;key&gt;</c> or <c>fetch: &lt;key&gt;</c>. A declared <c>inputs:</c> of a rewritten entry is dropped (the
    /// rule declares its own). A name whose alias names no rule of the right type stays, so it is reported as missing.
    /// Parallel branch stages are rewritten too. The same instance comes back when nothing is aliased.
    /// </summary>
    public static PipelineDefinition Apply(
        PipelineDefinition definition, IReadOnlyDictionary<string, string> aliases, IReadOnlyDictionary<string, RuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(aliases);
        ArgumentNullException.ThrowIfNull(rules);
        if (aliases.Count == 0)
        {
            return definition;
        }

        var rewriter = new Rewriter(aliases, rules);
        var stages = definition.Stages.Select(rewriter.Stage).ToList();
        return rewriter.Changed ? definition with { Stages = stages } : definition;
    }

    /// <summary>The name rule <paramref name="key"/>'s findings are attributed to (<c>&lt;name&gt;: &lt;finding&gt;</c>): the old
    /// name an alias maps to it (the first, in ordinal order, when there are several), so a converted check's findings read as
    /// they did; otherwise the key.</summary>
    public static string Label(string key, IReadOnlyDictionary<string, string> aliases)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(aliases);
        return aliases.Where(a => string.Equals(a.Value, key, StringComparison.Ordinal))
            .Select(a => a.Key)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault() ?? RuleReferences.Label(key);
    }

    private sealed class Rewriter(IReadOnlyDictionary<string, string> aliases, IReadOnlyDictionary<string, RuleDefinition> rules)
    {
        public bool Changed { get; private set; }

        /// <summary>The check rule <paramref name="guard"/> is an alias of, or <c>null</c>.</summary>
        private string? Check(string? guard) =>
            guard is not null && aliases.TryGetValue(guard, out var key) && rules.TryGetValue(key, out var rule) && rule.Type == UserPackRuleType.Check
                ? Mark(key)
                : null;

        /// <summary>The handler-slot name of the computation or data source <paramref name="handler"/> is an alias of, or
        /// <c>null</c>.</summary>
        private string? Handler(string? handler) =>
            handler is not null && aliases.TryGetValue(handler, out var key) && rules.TryGetValue(key, out var rule)
                && rule.Type is UserPackRuleType.Compute or UserPackRuleType.Fetch or UserPackRuleType.Render
                ? Mark(RuleHandlers.Name(rule.Type, key))
                : null;

        private string Mark(string value)
        {
            Changed = true;
            return value;
        }

        public StageDefinition Stage(StageDefinition stage)
        {
            var handler = Handler(stage.Handler);
            var stop = stage.Conversation?.Stop is { Guard: { } stopGuard } && Check(stopGuard) is { } stopRule ? stopRule : null;
            var disagreement = stage.Aggregate?.DisagreementGuard is { } d && Check(d) is { } disagreementRule ? disagreementRule : null;
            return stage with
            {
                Handler = handler ?? stage.Handler,
                HandlerInputs = handler is null ? stage.HandlerInputs : null,
                Handlers = [.. stage.Handlers.Select(h => Handler(h) ?? h)],
                Requires = Requires(stage.Requires),
                Validate = Validations(stage.Validate),
                Agents = [.. stage.Agents.Select(b => b with { Validate = Validations(b.Validate) })],
                Loop = stage.Loop is { } loop ? loop with { Requires = Requires(loop.Requires) } : null,
                Veto = [.. stage.Veto.Select(v => Check(v.Guard) is { } rule ? new VetoDefinition(null, null) { Rule = rule } : v)],
                Conversation = stop is null ? stage.Conversation : stage.Conversation! with { Stop = new ConversationStop(null, null) { Rule = stop } },
                Aggregate = disagreement is null
                    ? stage.Aggregate
                    : stage.Aggregate! with { DisagreementGuard = null, DisagreementInputs = null, DisagreementRule = disagreement },
                Map = stage.Map is { } map && Handler(map.Handler) is { } mapRule ? map with { Handler = mapRule, HandlerInputs = null } : stage.Map,
                Reduce = stage.Reduce is { } reduce && Handler(reduce.Handler) is { } reduceRule
                    ? reduce with { Handler = reduceRule, HandlerInputs = null }
                    : stage.Reduce,
                Parallel = stage.Parallel is { } parallel
                    ? parallel with { Branches = [.. parallel.Branches.Select(b => (IReadOnlyList<StageDefinition>)[.. b.Select(Stage)])] }
                    : null,
            };
        }

        private List<StageRequirement> Requires(IReadOnlyList<StageRequirement> requires) =>
            [.. requires.Select(r => r is GuardRequirement g && Check(g.Guard) is { } rule ? new RuleRequirement(rule) : r)];

        private List<StageValidation> Validations(IReadOnlyList<StageValidation> validations) =>
            [.. validations.Select(v => Check(v.Guard) is { } rule ? new StageValidation(null) { Rule = rule } : v)];
    }
}
