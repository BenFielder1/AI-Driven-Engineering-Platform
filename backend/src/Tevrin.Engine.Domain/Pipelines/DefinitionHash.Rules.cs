namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-513 (1.0.0, §3.8): check entries in the canonical JSON: a guard or agent entry as before, and a rule entry as
/// <c>{ rule: &lt;key&gt; }</c>. The <c>rule</c> key is written only for a rule entry, so a definition naming no rule hashes
/// as before.
/// </summary>
public static partial class DefinitionHash
{
    /// <summary>A <c>validate:</c> entry; FR-350's <c>agent</c> is omitted when unset, so a guard entry hashes as before.</summary>
    private static object? Validation(StageValidation v)
    {
        var o = new Obj();
        o.AddIfSet("guard", v.Guard);
        o.AddIfSet("agent", v.Agent);
        AddInputs(o, v.Inputs);
        o.AddIfSet(RuleReferences.RuleKey, v.Rule);
        return o;
    }

    /// <summary>A <c>veto:</c> entry.</summary>
    private static object? Veto(VetoDefinition v)
    {
        var o = new Obj();
        o.AddIfSet("guard", v.Guard);
        o.AddIfSet("agent", v.Agent);
        AddInputs(o, v.Inputs);
        o.AddIfSet(RuleReferences.RuleKey, v.Rule);
        return o;
    }

    /// <summary>A conversation's <c>stop</c>.</summary>
    private static Obj Stop(ConversationStop stop)
    {
        var o = new Obj();
        o.AddIfSet("guard", stop.Guard);
        o.AddIfSet("phrase", stop.Phrase);
        AddInputs(o, stop.Inputs);
        o.AddIfSet(RuleReferences.RuleKey, stop.Rule);
        return o;
    }

    /// <summary>An aggregate's <c>disagreement</c>, or <c>null</c> when it has none.</summary>
    private static Obj? Disagreement(AggregateDefinition aggregate) =>
        aggregate.DisagreementGuard is { } guard
            ? WithInputs(new Obj { ["guard"] = guard }, aggregate.DisagreementInputs)
            : aggregate.DisagreementRule is { } rule ? new Obj { [RuleReferences.RuleKey] = rule } : null;
}
