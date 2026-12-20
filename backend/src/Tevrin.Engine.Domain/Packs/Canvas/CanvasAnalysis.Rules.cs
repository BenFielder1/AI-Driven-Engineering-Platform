using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>
/// FR-513, FR-515, FR-516 (1.0.0 M95, D-1.0.0-57): the rules a canvas names. A validator, veto or requirement entry
/// <c>{ rule }</c> names a <c>check</c> rule of the pack; a <c>compute</c> node a <c>compute</c> rule and a <c>fetch</c> node a
/// <c>fetch</c> rule. A rule the pack lacks is <c>DEF_USER_PACK_REFERENCE</c>, one of the wrong type <c>DEF_RULE_INPUT</c>, both
/// on the node. Whether the rule parses and whether the place can supply each input it declares is the definition
/// validator's (<c>DEF_RULE_INPUT</c>, on the node the stage came from). A rule is parsed only to read the artefacts it
/// declares: a compute or fetch node with no <c>inputs</c> of its own takes the required ones as the stage's inputs, and
/// every artefact a named rule reads that the pack has a template for is declared in the definition.
/// </summary>
internal sealed partial class CanvasAnalysis
{
    private readonly Dictionary<string, RuleDefinition?> _parsed = new(StringComparer.Ordinal);

    /// <summary>The artefacts a node reads: its <c>inputs</c>, or, for a compute or fetch node with none, the required
    /// artefacts its rule declares, in declared order.</summary>
    public IReadOnlyList<string> InputsOf(CanvasNode node)
    {
        if (node.Data.Inputs.Count > 0 || !CanvasRuleNodes.IsRuleNode(node.Type) || node.Data.Rule is null)
        {
            return node.Data.Inputs;
        }

        return [.. ArtefactInputsOf(node.Data.Rule).Where(i => i is { Kind: DeclaredInputKind.Artifact, Optional: false }).Select(i => i.Artifact!).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The artefacts the rules the canvas names read (an artefact or its validator warnings) that the pack has
    /// templates for.</summary>
    public IEnumerable<string> RuleArtefacts() =>
        Nodes.SelectMany(n => n.Node.RuleKeys)
            .Distinct(StringComparer.Ordinal)
            .SelectMany(ArtefactInputsOf)
            .Select(i => i.Artifact!)
            .Where(_templates.ContainsKey);

    private void Checks(At at, IReadOnlyList<CanvasCheck> checks, string field)
    {
        for (var k = 0; k < checks.Count; k++)
        {
            if (checks[k].Rule is { } rule)
            {
                Rule(at, rule, UserPackRuleType.Check, $"{field}[{k}].rule");
            }
            else if (checks[k].Agent is { } agent)
            {
                Agent(at, agent, $"{field}[{k}]");
            }
        }
    }

    /// <summary>Validators and veto entries anywhere but an agent node, and requirements on a gate, flow or end node, would
    /// be dropped by the compiler, so each is <c>DEF_PARSE</c> on the node (and isn't a use of its rule or agent).</summary>
    private static void NoPlaceFor(At at, CanvasNode node)
    {
        (string Name, IReadOnlyList<CanvasCheck> Entries)[] lists = CanvasRuleNodes.IsRuleNode(node.Type)
            ? [("validators", node.Data.Validators), ("veto", node.Data.Veto)]
            : [("validators", node.Data.Validators), ("veto", node.Data.Veto), ("requires", node.Data.Requires)];
        foreach (var (name, _) in lists.Where(l => l.Entries.Count > 0))
        {
            at.Add(DefinitionErrorCodes.Parse, ".data." + name, $"A {node.Type.ToWire()} node has no '{name}'; remove them or move them to an agent node.");
        }
    }

    /// <summary>FR-515, FR-516: the required artefacts <paramref name="rule"/> reads, distinct, in declared order: a compute or
    /// fetch node's inputs when it names none.</summary>
    internal static IReadOnlyList<string> DefaultInputs(UserPackRule? rule) =>
        rule is null
            ? []
            : [.. ArtefactInputs(Parse(rule)).Where(i => i is { Kind: DeclaredInputKind.Artifact, Optional: false }).Select(i => i.Artifact!).Distinct(StringComparer.Ordinal)];

    private static RuleDefinition? Parse(UserPackRule rule) =>
        RuleParser.Parse(rule.Key, rule.Type, rule.Definition) is { IsValid: true } ok ? ok.Rule : null;

    private static IEnumerable<DeclaredInput> ArtefactInputs(RuleDefinition? rule) =>
        (rule?.Inputs?.Entries ?? []).Where(i => i.Kind is DeclaredInputKind.Artifact or DeclaredInputKind.ValidatorWarnings or DeclaredInputKind.ParseError && i.Artifact is not null);

    private void RuleNode(At at, CanvasNode node)
    {
        var type = CanvasRuleNodes.RuleTypeOf(node.Type);
        if (node.Data.Rule is not { } rule)
        {
            at.Add(DefinitionErrorCodes.Parse, ".data.rule", type switch
            {
                UserPackRuleType.Fetch => "Choose the data source ('fetch' rule) this node runs.",
                UserPackRuleType.Render => "Choose the template ('render' rule) this node runs.",
                _ => "Choose the computation ('compute' rule) this node runs.",
            });
        }
        else
        {
            Rule(at, rule, type, ".data.rule");
        }

        if (node.Data.Output is null)
        {
            at.Add(DefinitionErrorCodes.Parse, ".data.output", "Choose the artefact this node writes.");
        }
    }

    private void Rule(At at, string key, UserPackRuleType type, string field)
    {
        if (!_rules.TryGetValue(key, out var rule))
        {
            at.Add(DefinitionErrorCodes.UserPackReference, field, $"'{key}' isn't one of this pack's rules.");
        }
        else if (rule.Type != type)
        {
            var place = type switch
            {
                UserPackRuleType.Compute => "a Compute node runs a 'compute' rule",
                UserPackRuleType.Fetch => "a Data source node runs a 'fetch' rule",
                UserPackRuleType.Render => "a Render node runs a 'render' rule",
                _ => "a validator, veto or requirement names a 'check' rule",
            };
            at.Add(DefinitionErrorCodes.RuleInput, field, $"Rule '{key}' is a '{Common.EnumStrings.ToWire(rule.Type)}' rule; {place}.");
        }
    }

    /// <summary>The artefact inputs (<c>artifact</c>, <c>validator_warnings</c>) rule <paramref name="key"/> declares, or none
    /// when the pack lacks it or it doesn't parse.</summary>
    private IEnumerable<DeclaredInput> ArtefactInputsOf(string key)
    {
        if (!_parsed.TryGetValue(key, out var parsed))
        {
            parsed = _rules.TryGetValue(key, out var rule) ? Parse(rule) : null;
            _parsed[key] = parsed;
        }

        return ArtefactInputs(parsed);
    }
}
