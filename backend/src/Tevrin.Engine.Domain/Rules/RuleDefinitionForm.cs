using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// D-1.0.0-56 (1.0.0): a rule's definition is stored as <c>jsonb</c> and snapshotted with sorted keys, which loses mapping
/// order. So the mappings whose order matters, a computation's <c>let</c> and <c>output.value</c> (and, the same way, a
/// data source's <c>shape</c>), are stored as ordered lists: <c>let: [{ name, formula }]</c>, and in an output tree
/// <c>[{ name, formula }]</c> for a leaf or <c>[{ name, value: [ … ] }]</c> for a nested mapping. <see cref="Normalise"/>
/// writes that form on every write (the API, an import, the official-pack loader); <see cref="Export"/> turns it back into
/// mappings in declared order for a rule file. Both are pure, leave every other key as it is, and leave a check rule (or
/// anything that isn't a JSON object) unchanged, so existing rules and hashes don't change.
/// </summary>
public static class RuleDefinitionForm
{
    /// <summary>The key of an entry's name in the stored list form.</summary>
    public const string NameKey = "name";

    /// <summary>The key of a leaf's formula in the stored list form.</summary>
    public const string FormulaKey = "formula";

    /// <summary>The key of a nested mapping in the stored list form of an output tree.</summary>
    public const string ValueKey = "value";

    /// <summary>The stored form of <paramref name="definitionJson"/> (compact JSON); unchanged when there is nothing to
    /// convert or it isn't a JSON object.</summary>
    public static string Normalise(UserPackRuleType type, string definitionJson) => Convert(type, definitionJson, toList: true);

    /// <summary>The rule-file form of <paramref name="definitionJson"/>: the ordered lists back as mappings in their order.</summary>
    public static string Export(UserPackRuleType type, string definitionJson) => Convert(type, definitionJson, toList: false);

    private static string Convert(UserPackRuleType type, string definitionJson, bool toList)
    {
        ArgumentNullException.ThrowIfNull(definitionJson);

        // FR-521: JSON that isn't storable (a repeated key, which JsonNode refuses; an unpaired surrogate, which can't be
        // read as text) is left as it is, so the stored-JSON check reports it as VALIDATION rather than the request failing.
        return StoredJson.Problem(definitionJson) is null ? ConvertCore(type, definitionJson, toList) : definitionJson;
    }

    private static string ConvertCore(UserPackRuleType type, string definitionJson, bool toList)
    {
        if (type == UserPackRuleType.Check)
        {
            return definitionJson;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(definitionJson, documentOptions: new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (JsonException)
        {
            return definitionJson;
        }

        if (root is not JsonObject definition)
        {
            return definitionJson;
        }

        if (type == UserPackRuleType.Compute)
        {
            Replace(definition, "let", value => Entries(value, toList, tree: false));
            if (definition["output"] is JsonObject output)
            {
                Replace(output, ValueKey, value => Tree(value, toList));
            }
        }
        else if (type == UserPackRuleType.Render)
        {
            Replace(definition, "let", value => Entries(value, toList, tree: false)); // FR-618: as a computation's
        }
        else
        {
            Replace(definition, "shape", value => Tree(value, toList));
        }

        return definition.ToJsonString();
    }

    private static void Replace(JsonObject owner, string key, Func<JsonNode, JsonNode> convert)
    {
        if (owner[key] is { } value)
        {
            owner[key] = convert(value);
        }
    }

    /// <summary>An output tree: a scalar leaf as is; a mapping or list of entries converted, each nested mapping too.</summary>
    private static JsonNode Tree(JsonNode value, bool toList) =>
        value is JsonObject or JsonArray ? Entries(value, toList, tree: true) : value.DeepClone();

    /// <summary>
    /// Named entries in order, as a list of <c>{ name, formula | value }</c> (<paramref name="toList"/>) or a mapping. A node in
    /// neither shape (a list item that isn't an entry) is left as it is, so the parser reports it.
    /// </summary>
    private static JsonNode Entries(JsonNode value, bool toList, bool tree)
    {
        var entries = new List<(string Name, JsonNode? Value)>();
        switch (value)
        {
            case JsonObject map:
                entries.AddRange(map.Select(p => (p.Key, p.Value)));
                break;
            case JsonArray list:
                foreach (var item in list)
                {
                    if (item is not JsonObject entry || entry[NameKey] is not JsonValue name || name.GetValueKind() != JsonValueKind.String
                        || entry.Count != 2 || !(entry.ContainsKey(FormulaKey) || (tree && entry.ContainsKey(ValueKey))))
                    {
                        return value.DeepClone();
                    }

                    entries.Add((name.GetValue<string>(), entry[FormulaKey] ?? entry[ValueKey]));
                }

                break;
            default:
                return value.DeepClone();
        }

        if (!toList)
        {
            var map = new JsonObject();
            foreach (var (name, child) in entries)
            {
                if (map.ContainsKey(name))
                {
                    return value.DeepClone();
                }

                map[name] = child is null ? null : tree ? Tree(child, toList) : child.DeepClone();
            }

            return map;
        }

        var stored = new JsonArray();
        foreach (var (name, child) in entries)
        {
            var nested = tree && child is JsonObject or JsonArray;
            stored.Add(new JsonObject
            {
                [NameKey] = name,
                [nested ? ValueKey : FormulaKey] = child is null ? null : nested ? Tree(child, toList) : child.DeepClone(),
            });
        }

        return stored;
    }
}
