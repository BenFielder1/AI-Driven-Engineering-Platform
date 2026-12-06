using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-509, §4.120: a rule's <c>inputs:</c> as JSON, the same shapes the definition loader reads from YAML:
/// <c>name: output | aggregate | outcomes | run | now</c>, <c>name: { artifact, version?, optional? }</c>,
/// <c>name: { from_runs: { pipeline, artifact, window, status?, with_outcomes? } }</c> or
/// <c>name: { validator_warnings: &lt;artifact&gt; }</c>. Names are formula identifiers, at most
/// <see cref="DeclaredInputRules.MaxInputs"/>. Whether an input's artifact exists and its place can supply it is checked
/// where the rule is named (<c>DEF_RULE_INPUT</c>).
/// </summary>
internal static class RuleInputsJson
{
    public static DeclaredInputs? Parse(JsonElement inputs, string path, List<RuleDiagnostic> errors)
    {
        if (inputs.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path, "'inputs' is a mapping of input names to sources."));
            return null;
        }

        var entries = new List<DeclaredInput>();
        foreach (var property in inputs.EnumerateObject())
        {
            var at = path + "." + property.Name;
            if (!DeclaredInputRules.NamePattern().IsMatch(property.Name))
            {
                errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, at,
                    $"Input name '{property.Name}' must be lower-case letters, digits or '_', starting with a letter (at most 40 characters)."));
                continue;
            }

            if (Input(property.Name, property.Value, at, errors) is { } input)
            {
                entries.Add(input);
            }
        }

        if (entries.Count > DeclaredInputRules.MaxInputs)
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path, $"At most {DeclaredInputRules.MaxInputs} inputs may be declared, not {entries.Count}."));
        }

        return entries.Count == 0 ? null : new DeclaredInputs(entries);
    }

    private static DeclaredInput? Input(string name, JsonElement value, string path, List<RuleDiagnostic> errors)
    {
        void Error(string at, string message) => errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, at, message));

        if (value.ValueKind == JsonValueKind.String)
        {
            if (DeclaredInputRules.ScalarKind(value.GetString()) is { } kind)
            {
                return new DeclaredInput(name, kind);
            }

            Error(path, $"'{value.GetString()}' is not an input source: use output, aggregate, outcomes, run, now, or a mapping with artifact, from_runs or validator_warnings.");
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            Error(path, "An input is a source name or a mapping.");
            return null;
        }

        string[] allowed = [DeclaredInputRules.ArtifactKey, DeclaredInputRules.VersionKey, DeclaredInputRules.OptionalKey,
            DeclaredInputRules.FromRunsKey, DeclaredInputRules.ValidatorWarningsKey];
        foreach (var unknown in value.EnumerateObject().Where(p => !allowed.Contains(p.Name, StringComparer.Ordinal)))
        {
            Error(path + "." + unknown.Name, $"Unknown key '{unknown.Name}'.");
        }

        var sources = new[] { DeclaredInputRules.ArtifactKey, DeclaredInputRules.FromRunsKey, DeclaredInputRules.ValidatorWarningsKey }
            .Where(k => value.TryGetProperty(k, out _))
            .ToList();
        if (sources.Count != 1)
        {
            Error(path, "An input mapping needs exactly one of 'artifact', 'from_runs' and 'validator_warnings'.");
            return null;
        }

        if (sources[0] != DeclaredInputRules.ArtifactKey)
        {
            foreach (var key in new[] { DeclaredInputRules.VersionKey, DeclaredInputRules.OptionalKey }.Where(k => value.TryGetProperty(k, out _)))
            {
                Error(path + "." + key, $"'{key}' applies only to an 'artifact' input.");
            }
        }

        switch (sources[0])
        {
            case DeclaredInputRules.ArtifactKey:
                var version = InputVersion.Current;
                if (value.TryGetProperty(DeclaredInputRules.VersionKey, out var v)
                    && (v.ValueKind != JsonValueKind.String || !EnumStrings.TryParse(v.GetString(), out version)))
                {
                    Error(path + ".version", "'version' is current, pinned or all.");
                }

                var optional = false;
                if (value.TryGetProperty(DeclaredInputRules.OptionalKey, out var o))
                {
                    optional = o.ValueKind == JsonValueKind.True;
                    if (o.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        Error(path + ".optional", "'optional' is true or false.");
                    }
                }

                return new DeclaredInput(name, DeclaredInputKind.Artifact)
                {
                    Artifact = Text(value, DeclaredInputRules.ArtifactKey, path, errors),
                    Version = version,
                    Optional = optional,
                };
            case DeclaredInputRules.ValidatorWarningsKey:
                return new DeclaredInput(name, DeclaredInputKind.ValidatorWarnings) { Artifact = Text(value, DeclaredInputRules.ValidatorWarningsKey, path, errors) };
            default:
                return FromRuns(name, value.GetProperty(DeclaredInputRules.FromRunsKey), path + "." + DeclaredInputRules.FromRunsKey, errors);
        }
    }

    private static DeclaredInput? FromRuns(string name, JsonElement runs, string path, List<RuleDiagnostic> errors)
    {
        if (runs.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path, "Expected a mapping."));
            return null;
        }

        string[] allowed = ["pipeline", "artifact", "window", "status", "with_outcomes"];
        foreach (var unknown in runs.EnumerateObject().Where(p => !allowed.Contains(p.Name, StringComparer.Ordinal)))
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path + "." + unknown.Name, $"Unknown key '{unknown.Name}'."));
        }

        var status = GenericRunStatus.Completed;
        if (runs.TryGetProperty("status", out var s) && (s.ValueKind != JsonValueKind.String || !EnumStrings.TryParse(s.GetString(), out status)))
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path + ".status", "'status' is a generic run status."));
        }

        var definition = new RunsInputDefinition(Text(runs, "pipeline", path, errors) ?? string.Empty, Text(runs, "artifact", path, errors) ?? string.Empty, Text(runs, "window", path, errors) ?? string.Empty)
        {
            Status = status,
            WithOutcomes = runs.TryGetProperty("with_outcomes", out var w) && w.ValueKind == JsonValueKind.True,
        };
        return new DeclaredInput(name, DeclaredInputKind.FromRuns) { FromRuns = definition };
    }

    private static string? Text(JsonElement obj, string key, string path, List<RuleDiagnostic> errors)
    {
        if (obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(value.GetString()))
        {
            return value.GetString();
        }

        errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, path + "." + key, $"'{key}' is required text."));
        return null;
    }
}
