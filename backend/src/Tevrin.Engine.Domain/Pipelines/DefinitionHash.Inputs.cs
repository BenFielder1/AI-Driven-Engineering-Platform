using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-509 (1.0.0, §3.8): declared inputs in the canonical JSON, in the YAML's shape (<c>inputs</c> beside a guard; a handler
/// with inputs as <c>{ name, inputs }</c>). Written only when declared, so a definition without them hashes as before.
/// </summary>
public static partial class DefinitionHash
{
    /// <summary>FR-357, FR-376: a <c>from_runs</c> mapping; <c>with_outcomes</c> only when true (an input without it hashes
    /// as before).</summary>
    private static Obj FromRuns(RunsInputDefinition runs)
    {
        var from = new Obj
        {
            ["pipeline"] = runs.Pipeline,
            ["artifact"] = runs.Artifact,
            ["window"] = runs.Window,
            ["status"] = runs.Status.ToWire(),
        };
        if (runs.WithOutcomes)
        {
            from["with_outcomes"] = true;
        }

        // FR-619 (1.1.0): written only when set, so an input without them hashes as before.
        if (runs.Statuses is { } statuses)
        {
            from["statuses"] = statuses.Select(x => (object?)x).ToList();
        }

        if (runs.Anchor != RunsWindowAnchor.Now)
        {
            from["anchor"] = runs.Anchor.ToWire();
        }

        if (runs.CurrentOnly)
        {
            from["current_only"] = true;
        }

        return from;
    }

    /// <summary>
    /// A handler reference under <c>handler</c>, or (FR-515, FR-516) a rule reference as <c>compute: &lt;key&gt;</c> or
    /// <c>fetch: &lt;key&gt;</c> (a rule declares its own inputs), so a definition naming no rule hashes as before.
    /// </summary>
    private static void AddHandler(Obj obj, string? name, DeclaredInputs? inputs)
    {
        if (RuleHandlers.Parse(name) is { } rule)
        {
            obj[RuleHandlers.KeyOf(rule.Type)] = rule.Key;
            return;
        }

        obj.AddIfSet("handler", HandlerRef(name, inputs));
    }

    /// <summary>A handler reference: the plain name, or <c>{ name, inputs }</c> when it declares inputs.</summary>
    private static object? HandlerRef(string? name, DeclaredInputs? inputs) =>
        name is null || inputs is null ? name : new Obj { ["name"] = name, ["inputs"] = Inputs(inputs) };

    private static Obj WithInputs(Obj obj, DeclaredInputs? inputs)
    {
        AddInputs(obj, inputs);
        return obj;
    }

    private static void AddInputs(Obj obj, DeclaredInputs? inputs)
    {
        if (inputs is not null)
        {
            obj["inputs"] = Inputs(inputs);
        }
    }

    /// <summary>
    /// Each input under its name: a scalar source as its name; an artifact as <c>{ artifact, version }</c> (<c>version</c>
    /// always written, <c>optional</c> only when true); <c>{ from_runs: … }</c>; <c>{ validator_warnings: &lt;key&gt; }</c>.
    /// </summary>
    private static Obj Inputs(DeclaredInputs inputs)
    {
        var obj = new Obj();
        foreach (var input in inputs.Entries)
        {
            obj.Pairs.Add(new KeyValuePair<string, object?>(input.Name, Input(input)));
        }

        return obj;
    }

    private static object? Input(DeclaredInput input)
    {
        if (DeclaredInputRules.ScalarOf(input.Kind) is { } scalar)
        {
            return scalar;
        }

        switch (input.Kind)
        {
            case DeclaredInputKind.Artifact:
                var artifact = new Obj { ["artifact"] = input.Artifact, ["version"] = input.Version.ToWire() };
                if (input.Optional)
                {
                    artifact["optional"] = true;
                }

                return artifact;
            case DeclaredInputKind.FromRuns:
                return new Obj { ["from_runs"] = input.FromRuns is { } runs ? FromRuns(runs) : new Obj() };
            case DeclaredInputKind.ParseError:
                return new Obj { [DeclaredInputRules.ParseErrorKey] = input.Artifact };
            case DeclaredInputKind.Fetch:
                return new Obj { [DeclaredInputRules.FetchKey] = input.Rule };
            default:
                return new Obj { ["validator_warnings"] = input.Artifact };
        }
    }
}
