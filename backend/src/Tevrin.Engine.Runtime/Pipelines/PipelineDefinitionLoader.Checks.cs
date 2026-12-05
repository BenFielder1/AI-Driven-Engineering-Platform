using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Pipelines;

/// <summary>
/// Reading the check entries: <c>requires:</c>, <c>validate:</c>, <c>veto:</c>, <c>conversation.stop</c> and
/// <c>aggregate.disagreement</c>. Each names a guard (with FR-509 <c>inputs:</c> beside it), an agent where one is
/// allowed, a stop phrase, or (FR-513, 1.0.0, §4.120) a rule: <c>{ rule: &lt;key&gt; }</c>. A rule declares its own inputs,
/// so <c>inputs</c> beside <c>rule</c> is <c>DEF_PARSE</c>; the validator checks the rest.
/// </summary>
public static partial class PipelineDefinitionLoader
{
    private sealed partial class Mapper
    {
        private const string RuleKey = RuleReferences.RuleKey;

        private List<StageValidation> Validations(Obj owner) =>
            owner.List("validate", (item, itemPath) =>
            {
                // FR-350: { agent: <key> } names a validator agent; FR-513: { rule: <key> } a check rule; otherwise the entry
                // is a guard, as before.
                var v = AsObject(item, itemPath, ["guard", "agent", "inputs", RuleKey]);
                if (v is null)
                {
                    return null;
                }

                if (Rule(v) is { } rule)
                {
                    return new StageValidation(v.OptionalString("guard")) { Agent = v.OptionalString("agent"), Rule = rule };
                }

                return v.OptionalString("agent") is { } agent
                    ? new StageValidation(v.OptionalString("guard")) { Agent = agent, Inputs = InputsOf(v) }
                    : new StageValidation(v.String("guard")) { Inputs = InputsOf(v) };
            }).OfType<StageValidation>().ToList();

        private List<StageRequirement> Requirements(Obj owner, string key) =>
            owner.List(key, (node, path) =>
            {
                // FR-509: a guard requirement may add 'inputs' beside 'guard'.
                if (node is not YamlMapping map || (map.Entries.Count != 1 && !IsGuardWithInputs(map)))
                {
                    Error(path, "A requirement is one of { artifact_locked: <key> }, { no_pending_gates: { except: [...] } }, { guard: <name> }, { rule: <key> } or { input: <key> }.");
                    return null;
                }

                var (kind, value) = (map.Entries[0].Key.Value, map.Entries[0].Value);
                var valuePath = Join(path, kind);
                switch (kind)
                {
                    case "artifact_locked":
                        return new ArtifactLockedRequirement(Text(value, valuePath) ?? string.Empty);
                    case "guard" or "inputs" when IsGuardWithInputs(map) || kind == "guard":
                        var g = Object(map, path, ["guard", "inputs"]);
                        return new GuardRequirement(g.String("guard")) { Inputs = InputsOf(g) };
                    case RuleKey:
                        // FR-513: a check rule that blocks the stage when it finds anything.
                        return new RuleRequirement(Text(value, valuePath) ?? string.Empty);
                    case "input":
                        // FR-335: the run waits for a version of this input artifact.
                        return new InputRequirement(Text(value, valuePath) ?? string.Empty);
                    case "no_pending_gates":
                        if (value is YamlScalar { IsNull: true })
                        {
                            return new NoPendingGatesRequirement([]);
                        }

                        var obj = AsObject(value, valuePath, ["except"]);
                        return new NoPendingGatesRequirement(obj?.StringList("except") ?? []);
                    default:
                        Error(valuePath, $"Unknown requirement '{kind}'.");
                        return (StageRequirement?)null;
                }
            }).OfType<StageRequirement>().ToList();

        private static bool IsGuardWithInputs(YamlMapping map) =>
            map.Entries.Count == 2 && map.Entries.Select(e => e.Key.Value).Order(StringComparer.Ordinal).SequenceEqual(["guard", "inputs"]);

        /// <summary>FR-344: one <c>veto:</c> entry; the validator checks that exactly one of <c>guard</c>, <c>agent</c> and
        /// <c>rule</c> is set.</summary>
        private VetoDefinition? Veto(YamlNode node, string path) =>
            AsObject(node, path, ["guard", "agent", "inputs", RuleKey]) is { } obj
                ? new VetoDefinition(obj.OptionalString("guard"), obj.OptionalString("agent")) { Inputs = RuleOrInputs(obj, out var rule), Rule = rule }
                : null;

        /// <summary>FR-356: <c>stop: { guard } | { phrase } | { rule }</c>.</summary>
        private ConversationStop Stop(YamlMapping map, string path)
        {
            var s = Object(map, path, ["guard", "phrase", "inputs", RuleKey]);
            return new ConversationStop(s.OptionalString("guard"), s.OptionalString("phrase")) { Inputs = RuleOrInputs(s, out var rule), Rule = rule };
        }

        /// <summary>FR-346: <c>aggregate: { from, disagreement: { guard } | { rule } }</c>.</summary>
        private AggregateDefinition? Aggregate(Obj stage)
        {
            if (stage.Mapping("aggregate") is not { } aggregate)
            {
                return null;
            }

            var obj = Object(aggregate.Map, aggregate.Path, ["from", "disagreement"]);
            string? guard = null;
            string? rule = null;
            DeclaredInputs? inputs = null;
            if (obj.Mapping("disagreement") is { } disagreement)
            {
                var d = Object(disagreement.Map, disagreement.Path, ["guard", "inputs", RuleKey]);
                inputs = RuleOrInputs(d, out rule);
                guard = rule is null ? d.String("guard") : d.OptionalString("guard");
                if (rule is not null && guard is not null)
                {
                    Error(disagreement.Path, "'disagreement' needs exactly one of 'guard' and 'rule'.");
                }
            }

            return new AggregateDefinition(obj.String("from"), guard) { DisagreementInputs = inputs, DisagreementRule = rule };
        }

        /// <summary>The entry's <c>rule</c>, or <c>null</c>; <c>inputs</c> beside a rule is an error.</summary>
        private string? Rule(Obj entry)
        {
            if (entry.Get(RuleKey) is null)
            {
                return null;
            }

            if (entry.Get(DeclaredInputRules.InputsKey) is not null)
            {
                Error(Join(entry.Path, DeclaredInputRules.InputsKey), "A rule declares its own inputs; 'inputs' goes only beside a guard.");
            }

            return entry.String(RuleKey);
        }

        /// <summary>The entry's guard inputs, with its <c>rule</c> (when it names one, it has no inputs).</summary>
        private DeclaredInputs? RuleOrInputs(Obj entry, out string? rule)
        {
            rule = Rule(entry);
            return rule is null ? InputsOf(entry) : null;
        }
    }
}
