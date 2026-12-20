namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-513 (1.0.0, §4.120): <c>{ rule: &lt;key&gt; }</c> in <c>requires:</c>: a check rule of the pack that blocks the stage
/// when it finds anything. A rule declares its own inputs (never <c>output</c> here: the stage hasn't run).
/// </summary>
public sealed record RuleRequirement(string Rule) : StageRequirement;

/// <summary>FR-513, §4.120: where a rule is named and how its result is used.</summary>
public static class RuleReferences
{
    /// <summary>The wire key of a rule reference.</summary>
    public const string RuleKey = "rule";

    /// <summary>
    /// The key a <c>requires</c> rule's result has in <see cref="RunFacts.Guards"/>: <c>rule:&lt;key&gt;</c>, which can't be a
    /// guard name (those are <c>&lt;pack&gt;.&lt;name&gt;</c>).
    /// </summary>
    public static string FactKey(string rule) => RuleKey + ":" + rule;

    /// <summary>The name a rule's findings are attributed to in veto and disagreement findings (<c>&lt;name&gt;: &lt;finding&gt;</c>,
    /// as a guard's): its key.</summary>
    public static string Label(string rule) => rule;

    /// <summary>A check rule passes (a stop rule stops, a requirement is met) when it finds nothing; any finding vetoes,
    /// blocks, rejects or is a disagreement warning.</summary>
    public static GuardResult Verdict(IReadOnlyList<string> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        return findings.Count == 0 ? GuardResult.Pass : new GuardResult(false, [.. findings]);
    }

    /// <summary>Every rule <paramref name="stage"/> names, with its place, in a fixed order (requires, validate, the
    /// bindings' validate, veto, conversation stop, aggregate disagreement).</summary>
    public static IEnumerable<(string Rule, InputPlace Place, string Path)> Of(StageDefinition stage, string path)
    {
        ArgumentNullException.ThrowIfNull(stage);
        for (var j = 0; j < stage.Requires.Count; j++)
        {
            if (stage.Requires[j] is RuleRequirement requirement)
            {
                yield return (requirement.Rule, InputPlace.Requires, $"{path}.requires[{j}].rule");
            }
        }

        for (var j = 0; j < stage.Validate.Count; j++)
        {
            if (stage.Validate[j].Rule is { } rule)
            {
                yield return (rule, InputPlace.Validate, $"{path}.validate[{j}].rule");
            }
        }

        for (var b = 0; b < stage.Agents.Count; b++)
        {
            for (var j = 0; j < stage.Agents[b].Validate.Count; j++)
            {
                if (stage.Agents[b].Validate[j].Rule is { } rule)
                {
                    yield return (rule, InputPlace.Validate, $"{path}.agents[{b}].validate[{j}].rule");
                }
            }
        }

        for (var j = 0; j < stage.Veto.Count; j++)
        {
            if (stage.Veto[j].Rule is { } rule)
            {
                yield return (rule, InputPlace.Veto, $"{path}.veto[{j}].rule");
            }
        }

        if (stage.Conversation?.Stop?.Rule is { } stop)
        {
            yield return (stop, InputPlace.Stop, path + ".conversation.stop.rule");
        }

        if (stage.Aggregate?.DisagreementRule is { } disagreement)
        {
            yield return (disagreement, InputPlace.Disagreement, path + ".aggregate.disagreement.rule");
        }
    }

    /// <summary>
    /// FR-513, §6 <c>DEFINITION_UNAVAILABLE</c>: the rules <paramref name="definition"/> names that <paramref name="rules"/>
    /// (its pack's) can't run where they are named: missing, not a <c>check</c> rule, or reading an input the place can't
    /// supply (an artifact the definition doesn't declare, <see cref="DeclaredInputRules.Problem"/>). Distinct keys, in stage
    /// order. For a stored (pinned) definition, which the registry didn't validate against the pack's current rules. FR-515,
    /// FR-516: a <c>compute:</c> or <c>fetch:</c> reference must name a rule of that type.
    /// </summary>
    public static IReadOnlyList<string> Unrunnable(PipelineDefinition definition, IReadOnlyDictionary<string, Rules.RuleDefinition> rules)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(rules);
        var unrunnable = new List<string>();
        foreach (var stage in definition.AllStages)
        {
            // FR-515, FR-516: then the computations and data sources it names where a handler is.
            var named = Of(stage, string.Empty).Select(r => (r.Rule, r.Place, Type: Packs.UserPackRuleType.Check))
                .Concat(RuleHandlers.Of(stage, string.Empty).Select(r => (r.Rule, r.Place, r.Type)));
            foreach (var (key, place, type) in named)
            {
                var runnable = rules.TryGetValue(key, out var rule)
                    && rule.Type == type
                    && (rule.Inputs?.Entries ?? []).All(input =>
                        (input.Kind is not (DeclaredInputKind.Artifact or DeclaredInputKind.ValidatorWarnings or DeclaredInputKind.ParseError) || definition.FindArtifact(input.Artifact) is not null)
                        && (input.Kind != DeclaredInputKind.Fetch || (input.Rule is not null && rules.GetValueOrDefault(input.Rule) is Rules.FetchRule))
                        && DeclaredInputRules.Problem(place, input, stage, definition) is null);
                if (!runnable && !unrunnable.Contains(key, StringComparer.Ordinal))
                {
                    unrunnable.Add(key);
                }
            }
        }

        return unrunnable;
    }
}
