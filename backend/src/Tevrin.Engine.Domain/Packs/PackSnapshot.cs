using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Engine.Domain.Packs.CanonicalJson;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-463, §4.104 (1.0.0): a pack's behaviour as canonical JSON, and its content hash (lower-case hex SHA-256 of the
/// JSON's UTF-8 bytes). The JSON is
/// <c>{ "format": 1, "agents": [...], "artifacts": [...], "tools": [...], "rules": [...], "flows": [...], "pipelines": [{ id, definition }] }</c>
/// with keys sorted, no insignificant whitespace, LF line endings and each component list sorted by key, so the order
/// components were added in doesn't change the hash. Stored JSON (schemas, flow configs, rule definitions) is written
/// canonically too, so its formatting and key order don't either. A pipeline is its compiled definition's canonical JSON
/// (<see cref="DefinitionHash.CanonicalJson"/>), so canvas positions aren't in it; nor are the pack title, the listing,
/// rule examples or any secret value (a tool carries only the secret <em>names</em> its headers reference). FR-522 (M101):
/// a pack with secrets adds <c>"secrets": [{ name, description, providedBy }]</c>, sorted by name.
/// </summary>
public sealed record PackSnapshot(string Json, string ContentHash)
{
    /// <summary>The snapshot format this class writes.</summary>
    public const int Format = 1;

    /// <summary>
    /// The snapshot of <paramref name="content"/>, whose pipelines compile to <paramref name="definitions"/> (by pipeline
    /// key; a snapshot is taken only of a pack whose pipelines compile, FR-466). Definitions of keys the pack doesn't
    /// have are ignored.
    /// </summary>
    /// <exception cref="ArgumentException">A pipeline of the pack has no definition.</exception>
    public static PackSnapshot From(
        UserPackContent content, IReadOnlyDictionary<string, PipelineDefinition> definitions, OfficialDataSources? official = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(definitions);
        var root = new Obj
        {
            ["format"] = Format,
            ["agents"] = Sorted(content.Agents.Select(a => (a.Key, Agent(a)))),
            ["artifacts"] = Sorted(content.Artifacts.Select(a => (a.Key, Artifact(a)))),
            ["tools"] = Sorted(content.Tools.Select(t => (t.Key, Tool(t)))),
            ["rules"] = Sorted(content.Rules.Select(r => (r.Key, Rule(r)))),
            ["flows"] = Sorted(content.Flows.Select(f => (f.Key, Flow(f)))),
            ["pipelines"] = Sorted(content.Pipelines.Select(p => (p.Key, Pipeline(p, definitions)))),
        };

        // FR-522 (M101): the secrets' names, descriptions and providers, so a published version fixes who provides each.
        // Written only when the pack has secrets, so the snapshot (and hash) of a pack without any is unchanged.
        if (content.Secrets.Count > 0)
        {
            root["secrets"] = Sorted(content.Secrets.Select(s => (s.Name, Secret(s))));
        }

        // FR-624 (1.1.0): a project copy's kept official data sources (their keys and the official pack), so its runs read
        // them as the official pack's. Written only when there are any, so every other snapshot (and hash) is unchanged.
        if (official is { DataSources.Count: > 0 })
        {
            root["official"] = new Obj
            {
                ["pack"] = official.PackId,
                ["dataSources"] = official.DataSources.Order(StringComparer.Ordinal).Select(k => (object?)k).ToList(),
            };
        }

        var json = Write(root);
        return new PackSnapshot(json, Artifacts.ContentHash.Compute(json));
    }

    /// <summary>
    /// FR-464: a stored snapshot (<c>pack_versions.snapshot</c>, <c>jsonb</c>, which keeps the JSON's meaning but not its
    /// bytes) written canonically again, with its content hash; <c>null</c> when it isn't JSON. The caller compares the
    /// hash with the stored <c>content_hash</c> before trusting the content.
    /// </summary>
    public static PackSnapshot? FromStored(string storedJson)
    {
        ArgumentNullException.ThrowIfNull(storedJson);
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(storedJson);
            var json = Write(document.RootElement.Clone());
            return new PackSnapshot(json, Artifacts.ContentHash.Compute(json));
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static Obj Agent(UserPackAgent a)
    {
        var obj = new Obj
        {
            ["key"] = a.Key,
            ["title"] = a.Title,
            ["description"] = a.Description,
            ["prompt"] = a.Prompt,
            ["promptVersion"] = a.PromptVersion,
            ["model"] = a.Model,
            ["tools"] = a.Tools.Select(t => (object?)t).ToList(),
        };

        // FR-609: only when set, so a pack whose agents have no provider choice keeps its content hash.
        if (a.Provider is { } provider)
        {
            obj["provider"] = Common.EnumStrings.ToWire(provider);
        }

        return obj;
    }

    private static Obj Artifact(UserPackArtifactTemplate a) => new()
    {
        ["key"] = a.Key,
        ["title"] = a.Title,
        ["format"] = a.Format.ToWire(),
        ["schema"] = Parsed(a.Schema),
        ["skeleton"] = a.Skeleton,
        ["approval"] = a.Approval.ToWire(),
        ["cascade"] = a.Cascade.ToWire(),
        ["input"] = a.Input,
        ["scope"] = a.Scope.ToWire(),
    };

    private static Obj Tool(UserPackTool t)
    {
        var headers = new Obj();
        foreach (var (name, value) in t.Headers)
        {
            headers[name] = value;
        }

        return new Obj
        {
            ["key"] = t.Key,
            ["title"] = t.Title,
            ["description"] = t.Description,
            ["inputSchema"] = Parsed(t.InputSchema),
            ["method"] = t.Method.ToUpperInvariant(),
            ["url"] = t.Url,
            ["headers"] = headers,
            ["secretNames"] = t.SecretNames.Select(n => (object?)n).ToList(),
            ["tier"] = t.Tier.ToWire(),
        };
    }

    private static Obj Secret(UserPackSecret s) => new()
    {
        ["name"] = s.Name,
        ["description"] = s.Description,
        ["providedBy"] = s.ProvidedBy.ToWire(),
    };

    private static Obj Rule(UserPackRule r) => new()
    {
        ["key"] = r.Key,
        ["type"] = r.Type.ToWire(),
        ["definition"] = Parsed(r.Definition),
    };

    private static Obj Flow(UserPackFlow f) => new()
    {
        ["key"] = f.Key,
        ["title"] = f.Title,
        ["kind"] = f.Kind.ToWire(),
        ["config"] = Parsed(f.Config),
    };

    private static Obj Pipeline(UserPackPipeline p, IReadOnlyDictionary<string, PipelineDefinition> definitions)
    {
        if (!definitions.TryGetValue(p.Key, out var definition))
        {
            throw new ArgumentException($"Pipeline '{p.Key}' has no compiled definition.", nameof(definitions));
        }

        return new Obj { ["id"] = p.Key, ["definition"] = new Raw(DefinitionHash.CanonicalJson(definition)) };
    }

    /// <summary>Components ordered by key (ordinal), ties (duplicate keys) by their canonical JSON, so the order they
    /// were given in never matters.</summary>
    private static List<object?> Sorted(IEnumerable<(string Key, Obj Value)> components) =>
    [
        .. components
            .Select(c => (c.Key, Json: Write(c.Value)))
            .OrderBy(c => c.Key, StringComparer.Ordinal)
            .ThenBy(c => c.Json, StringComparer.Ordinal)
            .Select(c => (object?)new Raw(c.Json)),
    ];
}

/// <summary>FR-624 (1.1.0): the official data sources a project copy keeps (<see cref="OfficialPackNames.KeptDataSources"/>)
/// and the official pack they are from, as its snapshot records them.</summary>
public sealed record OfficialDataSources(string PackId, IReadOnlyCollection<string> DataSources);
