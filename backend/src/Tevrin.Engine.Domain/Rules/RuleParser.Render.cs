using System.Text.Json;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-618 (1.1.0, §4.129): reading a template rule: <c>{ inputs?, let?, format: markdown | text, template }</c>. <c>let</c>
/// is read as a computation's (a mapping in a rule file, the stored list form otherwise, D-1.0.0-56). The template is read
/// by <see cref="RuleTemplateParser"/> over the inputs, the <c>let</c> names and the place names; its problems carry their
/// offset in the template (<c>FORMULA_SYNTAX</c>, <c>FORMULA_UNKNOWN_NAME</c>, <c>FORMULA_LIMIT</c>).
/// </summary>
public static partial class RuleParser
{
    /// <summary>FR-618: the longest template rule definition, as JSON text: a 60,000-character template, escaped, with its
    /// inputs and <c>let</c> names.</summary>
    public const int MaxRenderDefinitionLength = 256 * 1024;

    private static readonly string[] RenderKeys = ["key", "type", "inputs", "let", "format", "template"];

    private static RenderRule? ReadRender(string key, JsonElement definition, List<RuleDiagnostic> errors)
    {
        var reader = new DefinitionReader(errors);
        reader.UnknownKeys(definition, RenderKeys, "a template rule");
        var inputs = definition.TryGetProperty("inputs", out var i) && i.ValueKind != JsonValueKind.Null ? RuleInputsJson.Parse(i, "inputs", errors) : null;
        var scope = new ScopeNames(inputs);
        reader.Scope = scope;
        var lets = ReadLets(reader, definition, scope, "A template rule");

        var format = RenderFormat.Markdown;
        if (!definition.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || !EnumStrings.TryParse(f.GetString(), out format))
        {
            reader.Error("format", "'format' is required: markdown or text.");
        }

        RenderTemplate? template = null;
        if (!definition.TryGetProperty("template", out var t) || t.ValueKind != JsonValueKind.String || t.GetString()!.Length == 0)
        {
            reader.Error("template", "'template' is required: the document's text with {{ formula }}, {{#if}} and {{#each}} tags.");
        }
        else
        {
            template = RuleTemplateParser.Parse(t.GetString()!, scope.Names, errors, scope.Saw);
        }

        return reader.Failed || template is null ? null : new RenderRule(key, lets, format, template)
        {
            Inputs = inputs,
            PlaceNames = scope.PlaceNamesRead(),
        };
    }
}
