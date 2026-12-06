using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-513 (1.0.0): a whole rule file (<c>&lt;key&gt;.rule.yaml</c>, read as JSON): <c>key</c>, <c>type</c>, optional
/// <c>title</c> and <c>examples</c>, and the rest, which is the rule's <see cref="Definition"/> (the
/// <c>pack_rules.definition</c> column). <see cref="Parse"/> splits a file and parses its definition.
/// </summary>
public sealed record RuleDocument(string Key, UserPackRuleType Type, string Title, string Definition, string? Examples)
{
    /// <summary>Splits <paramref name="document"/> into a rule; <c>null</c> with diagnostics when its <c>key</c> or
    /// <c>type</c> is missing or the definition has problems. The definition is in its stored form (D-1.0.0-56,
    /// <see cref="RuleDefinitionForm.Normalise"/>); <paramref name="origin"/> decides the official-only fields (FR-517).</summary>
    public static (RuleDocument? Document, RuleParseResult Parsed) Parse(JsonElement document, RuleOrigin origin = RuleOrigin.User)
    {
        if (document.ValueKind != JsonValueKind.Object)
        {
            return (null, new RuleParseResult(null, [new RuleDiagnostic(DefinitionErrorCodes.Parse, "$", "A rule file is a mapping.")]));
        }

        var key = document.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
        var typeText = document.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        var errors = new List<RuleDiagnostic>();
        if (string.IsNullOrEmpty(key) || !PackKeys.IsValidKey(PackComponentKind.Rule, key))
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "key", "'key' is required: lower-case letters, digits and '-', starting with a letter."));
        }

        if (!EnumStrings.TryParse<UserPackRuleType>(typeText, out var type))
        {
            errors.Add(new RuleDiagnostic(DefinitionErrorCodes.Parse, "type", $"'type' is required: one of {string.Join(", ", EnumStrings.Values<UserPackRuleType>())}."));
        }

        if (errors.Count > 0)
        {
            return (null, new RuleParseResult(null, errors));
        }

        var title = document.TryGetProperty("title", out var ti) && ti.ValueKind == JsonValueKind.String ? ti.GetString()! : key!;
        var examples = document.TryGetProperty("examples", out var ex) ? ex.GetRawText() : null;
        var definition = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in document.EnumerateObject().Where(p => p.Name is not ("key" or "type" or "title" or "examples")))
        {
            definition[property.Name] = property.Value;
        }

        var json = RuleDefinitionForm.Normalise(type, JsonSerializer.Serialize(definition));
        var parsed = RuleParser.Parse(key!, type, json, origin);
        return (parsed.IsValid ? new RuleDocument(key!, type, title, json, examples) : null, parsed);
    }
}
