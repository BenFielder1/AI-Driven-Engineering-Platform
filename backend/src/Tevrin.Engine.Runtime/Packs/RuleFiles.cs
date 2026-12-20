using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-513: a rule read from <c>rules/&lt;key&gt;.rule.yaml</c>: its type, title, definition (JSON) and examples
/// (JSON array text, or <c>null</c>).</summary>
public sealed record ImportedRule(string Path, string Key, UserPackRuleType Type, string Title, string Definition, string? Examples);

/// <summary>
/// FR-462, FR-513 (1.0.0 M94): the <c>.rule.yaml</c> file of a user pack's rule, written by <see cref="PackExport"/> and read
/// by <see cref="PackImportReader"/>. A file is a mapping: <c>key</c> (optional; it must match the file name),
/// <c>type</c>, <c>title</c> (default: the key) and <c>examples</c> (a list of <c>{ name, inputs, findings }</c>); every
/// other key is the rule's definition (<c>inputs</c>, <c>checks</c>, as <see cref="RuleDocument"/> splits one). The writer
/// lays keys out in a fixed order (the file's own keys, then <c>inputs</c>, <c>checks</c>, the rest by name; in a check
/// <c>id</c>, <c>kind</c>, <c>when</c>, the kind's parameters in catalogue order, <c>message</c>, the rest by name; any
/// other mapping by name), so the export doesn't depend on how the database stored the JSON. Strings are double-quoted,
/// so every value reads back unchanged.
/// </summary>
public static class RuleFiles
{
    private static readonly string[] FileKeys = ["key", "type", "title", "examples"];

    /// <summary>The definition's top-level members in file order (check, then computation, then data source fields).</summary>
    private static readonly string[] TopLevelOrder =
        ["inputs", "checks", "let", "base", "requests", "output", "shape", "format", "fail_when", "wait_when", "outcomes", "template", "error_codes"];

    /// <summary>Members whose mappings keep their declared order (FR-515, FR-516: the output is written in that order).</summary>
    private static readonly string[] OrderedMembers = ["let", "output", "shape"];

    /// <summary>The file of <paramref name="rule"/>.</summary>
    public static string Write(UserPackRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var yaml = new StringBuilder()
            .Append("key: ").Append(PackYaml.Quote(rule.Key)).Append('\n')
            .Append("type: ").Append(rule.Type.ToWire()).Append('\n')
            .Append("title: ").Append(PackYaml.Quote(rule.Title)).Append('\n');
        // D-1.0.0-56: a computation's let and output.value (and a data source's shape) are stored as ordered lists and
        // exported as mappings in that order.
        using var definition = JsonDocument.Parse(RuleDefinitionForm.Export(rule.Type, rule.Definition));
        if (definition.RootElement.ValueKind == JsonValueKind.Object)
        {
            var members = definition.RootElement.EnumerateObject()
                .Where(p => !FileKeys.Contains(p.Name, StringComparer.Ordinal))
                .OrderBy(p => Array.IndexOf(TopLevelOrder, p.Name) is var i and >= 0 ? i : TopLevelOrder.Length)
                .ThenBy(p => p.Name, StringComparer.Ordinal);
            foreach (var member in members)
            {
                Member(yaml, member.Name, member.Value, 0, member.Name == "checks" ? Check : null, ordered: OrderedMembers.Contains(member.Name, StringComparer.Ordinal));
            }
        }

        if (rule.Examples is { } examplesJson)
        {
            using var examples = JsonDocument.Parse(examplesJson);
            if (examples.RootElement.ValueKind == JsonValueKind.Array && examples.RootElement.GetArrayLength() > 0)
            {
                Member(yaml, "examples", examples.RootElement, 0, Example);
            }
        }

        return yaml.ToString();
    }

    /// <summary>Reads a rule file (already read from YAML as <paramref name="root"/>), recording each problem.</summary>
    internal static ImportedRule? Read(string path, string fileKey, JsonElement root, Action<string?, string> problem)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            problem(null, "A rule file is a mapping: key, type, title, inputs, checks and examples.");
            return null;
        }

        var failed = false;
        void Fail(string? field, string message)
        {
            failed = true;
            problem(field, message);
        }

        if (root.TryGetProperty("key", out var k) && !(k.ValueKind == JsonValueKind.String && k.GetString() == fileKey))
        {
            Fail("key", $"The key doesn't match the file name '{fileKey}'.");
        }

        var typeText = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        if (!EnumStrings.TryParse<UserPackRuleType>(typeText, out var type))
        {
            Fail("type", $"'type' is required: one of {string.Join(", ", EnumStrings.Values<UserPackRuleType>())}.");
        }

        string? title = fileKey;
        if (root.TryGetProperty("title", out var ti) && ti.ValueKind != JsonValueKind.Null)
        {
            title = ti.ValueKind == JsonValueKind.String ? ti.GetString() : null;
            if (title is null)
            {
                Fail("title", "Give text.");
            }
        }

        string? examples = null;
        if (root.TryGetProperty("examples", out var ex) && ex.ValueKind != JsonValueKind.Null)
        {
            if (ex.ValueKind != JsonValueKind.Array)
            {
                Fail("examples", "Give a list of { name, inputs, findings }.");
            }

            examples = ex.GetRawText();
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var member in root.EnumerateObject().Where(p => !FileKeys.Contains(p.Name, StringComparer.Ordinal)))
            {
                member.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        // D-1.0.0-56: stored with a computation's let and output.value (a data source's shape) as ordered lists.
        return failed ? null : new ImportedRule(path, fileKey, type, title!, RuleDefinitionForm.Normalise(type, Encoding.UTF8.GetString(buffer.ToArray())), examples);
    }

    /// <summary>A check, as a list item: <c>id</c>, <c>kind</c>, <c>when</c>, the kind's parameters in catalogue order,
    /// <c>message</c>, then the rest by name.</summary>
    private static void Check(StringBuilder yaml, JsonElement check, int indent)
    {
        var kind = check.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? CheckKinds.Find(k.GetString()) : null;
        var parameters = kind?.Parameters.Select(p => p.Name).ToList() ?? [];
        int Rank(string name) => name switch
        {
            "id" => 0,
            "kind" => 1,
            "when" => 2,
            "message" => 1000,
            _ => parameters.IndexOf(name) is >= 0 and var i ? 3 + i : 2000,
        };
        Mapping(yaml, check.EnumerateObject().OrderBy(p => Rank(p.Name)).ThenBy(p => p.Name, StringComparer.Ordinal), indent, firstInline: true);
    }

    /// <summary>An example, as a list item: <c>name</c>, <c>inputs</c>, <c>findings</c>, then the rest by name.</summary>
    private static void Example(StringBuilder yaml, JsonElement example, int indent)
    {
        int Rank(string name) => name switch { "name" => 0, "inputs" => 1, "findings" => 2, _ => 3 };
        Mapping(yaml, example.EnumerateObject().OrderBy(p => Rank(p.Name)).ThenBy(p => p.Name, StringComparer.Ordinal), indent, firstInline: true);
    }

    /// <summary>A block mapping's members at <paramref name="indent"/> spaces; with <paramref name="firstInline"/> the first
    /// follows a list item's <c>- </c> on the same line.</summary>
    private static void Mapping(StringBuilder yaml, IEnumerable<JsonProperty> members, int indent, bool firstInline, bool ordered = false)
    {
        var first = firstInline;
        foreach (var member in members)
        {
            if (!first)
            {
                yaml.Append(' ', indent);
            }

            first = false;
            Member(yaml, member.Name, member.Value, indent, null, ordered);
        }
    }

    /// <summary>One <c>name: value</c> member, its line already indented to <paramref name="indent"/>: a non-empty mapping
    /// as a nested block, a list holding mappings as block items (each through <paramref name="item"/> when given), anything
    /// else in flow style.</summary>
    private static void Member(StringBuilder yaml, string name, JsonElement value, int indent, Action<StringBuilder, JsonElement, int>? item, bool ordered = false)
    {
        yaml.Append(PackYaml.Key(name)).Append(':');
        switch (value.ValueKind)
        {
            case JsonValueKind.Object when value.EnumerateObject().Any():
                yaml.Append('\n');
                Mapping(yaml, ordered ? value.EnumerateObject() : value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal), indent + 2, firstInline: false, ordered);
                break;
            case JsonValueKind.Array when value.EnumerateArray().Any(e => e.ValueKind == JsonValueKind.Object && e.EnumerateObject().Any()):
                yaml.Append('\n');
                foreach (var element in value.EnumerateArray())
                {
                    yaml.Append(' ', indent + 2).Append("- ");
                    if (element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Any())
                    {
                        if (item is not null)
                        {
                            item(yaml, element, indent + 4);
                        }
                        else
                        {
                            Mapping(yaml, element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal), indent + 4, firstInline: true);
                        }
                    }
                    else
                    {
                        yaml.Append(Flow(element)).Append('\n');
                    }
                }

                break;
            default:
                yaml.Append(' ').Append(Flow(value)).Append('\n');
                break;
        }
    }

    /// <summary>A value in flow style, with mappings' keys sorted (so the bytes don't depend on storage order).</summary>
    private static string Flow(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(", ", value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"{PackYaml.Key(p.Name)}: {Flow(p.Value)}")) + "}",
        JsonValueKind.Array => "[" + string.Join(", ", value.EnumerateArray().Select(Flow)) + "]",
        _ => PackYaml.Flow(value),
    };
}
