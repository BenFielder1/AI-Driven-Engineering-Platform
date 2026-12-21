using System.Text.Json;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// FR-464 (1.0.0): a user pack version as the engine runs it, read from its snapshot only (§4.104): each pipeline's
/// definition (loaded, hashed, with <see cref="LoadedPipelineDefinition.PackId"/> = <see cref="EnginePackId"/>), each
/// agent's prompt template (<see cref="UserPackAgents.TemplateSource"/>, carrying its prompt version) and each <c>json</c>
/// template's schema (<c>&lt;key&gt;.schema.json</c>). FR-456 (M91): each HTTP tool by key (no secret values: the snapshot
/// names secrets only). Immutable; shared by every version with the same content hash.
/// </summary>
public sealed record UserPackVersion(
    string ContentHash,
    IReadOnlyDictionary<string, LoadedPipelineDefinition> Pipelines,
    IReadOnlyDictionary<string, string> Prompts,
    IReadOnlyDictionary<string, string> Schemas)
{
    /// <summary>FR-456: the version's HTTP tools by key.</summary>
    public IReadOnlyDictionary<string, UserPackTool> Tools { get; init; } = new Dictionary<string, UserPackTool>(StringComparer.Ordinal);

    /// <summary>FR-513 (PR 4): the version's rules by key, parsed from its snapshot.</summary>
    public Rules.PackRuleSet Rules { get; init; } = Tevrin.Engine.Runtime.Rules.PackRuleSet.Empty;

    /// <summary>FR-522 (M101): the version's secrets with who provides each, by name order (none in a snapshot written
    /// before M101, or of a pack without secrets: every secret is then the publisher's).</summary>
    public IReadOnlyList<UserPackSecret> Secrets { get; init; } = [];

    /// <summary>FR-624 (1.1.0): the official data sources a project copy kept, read as the official pack's and run with
    /// the operator's secrets (its <c>PackId</c>'s); <c>null</c> for every other version.</summary>
    public OfficialDataSources? Official { get; init; }

    /// <summary>The version's size for the caches: its snapshot's length in characters.</summary>
    public long Size { get; init; }

    /// <summary>The engine pack id prompts and schemas are looked up by (<see cref="UserPackIds.ForContentHash"/>).</summary>
    public string EnginePackId => UserPackIds.ForContentHash(ContentHash);

    /// <summary>
    /// The version a snapshot describes: <paramref name="snapshot"/> is canonical snapshot JSON (as <see cref="PackSnapshot"/>
    /// writes it, or a stored one written canonically again). <c>null</c> when it doesn't have the snapshot's shape or a
    /// pipeline's definition doesn't load.
    /// </summary>
    public static UserPackVersion? FromSnapshot(PackSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        try
        {
            using var document = JsonDocument.Parse(snapshot.Json);
            var root = document.RootElement;
            var packId = UserPackIds.ForContentHash(snapshot.ContentHash);
            var prompts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var agent in root.GetProperty("agents").EnumerateArray())
            {
                prompts[agent.GetProperty("key").GetString()!] =
                    UserPackAgents.TemplateSource(agent.GetProperty("prompt").GetString() ?? string.Empty, agent.GetProperty("promptVersion").GetInt32());
            }

            var schemas = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var artifact in root.GetProperty("artifacts").EnumerateArray())
            {
                if (artifact.GetProperty("format").GetString() == "json"
                    && artifact.GetProperty("schema") is { ValueKind: JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False } schema)
                {
                    schemas[UserPackAgents.SchemaNameOf(artifact.GetProperty("key").GetString()!)] = schema.GetRawText();
                }
            }

            var pipelines = new Dictionary<string, LoadedPipelineDefinition>(StringComparer.Ordinal);
            foreach (var pipeline in root.GetProperty("pipelines").EnumerateArray())
            {
                var key = pipeline.GetProperty("id").GetString()!;
                var canonical = pipeline.GetProperty("definition").GetRawText();
                if (PipelineDefinitionLoader.Parse(canonical).Definition is not { } definition)
                {
                    return null;
                }

                pipelines[definition.Pipeline] = new LoadedPipelineDefinition(
                    packId, key, definition, DefinitionHash.Compute(definition), DefinitionHash.CanonicalJson(definition), []);
            }

            var tools = new Dictionary<string, UserPackTool>(StringComparer.Ordinal);
            if (root.TryGetProperty("tools", out var toolList))
            {
                foreach (var tool in toolList.EnumerateArray())
                {
                    var parsed = ToolOf(tool);
                    tools[parsed.Key] = parsed;
                }
            }

            // FR-513: §4.104's rules, { key, type, definition } (the examples aren't in the snapshot).
            var rules = new List<UserPackRule>();
            if (root.TryGetProperty("rules", out var ruleList))
            {
                rules.AddRange(ruleList.EnumerateArray().Select(r => new UserPackRule(
                    r.GetProperty("key").GetString()!,
                    Tevrin.Engine.Domain.Common.EnumStrings.Parse<UserPackRuleType>(r.GetProperty("type").GetString()!),
                    string.Empty,
                    r.GetProperty("definition").GetRawText())));
            }

            var secrets = new List<UserPackSecret>();
            if (root.TryGetProperty("secrets", out var secretList))
            {
                secrets.AddRange(secretList.EnumerateArray().Select(s => new UserPackSecret(
                    s.GetProperty("name").GetString()!,
                    s.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null,
                    Tevrin.Engine.Domain.Common.EnumStrings.Parse<UserPackSecretProvider>(s.GetProperty("providedBy").GetString()!))));
            }

            OfficialDataSources? official = null;
            if (root.TryGetProperty("official", out var kept) && kept.ValueKind == JsonValueKind.Object)
            {
                official = new OfficialDataSources(
                    kept.GetProperty("pack").GetString()!,
                    [.. kept.GetProperty("dataSources").EnumerateArray().Select(k => k.GetString()!)]);
            }

            return new UserPackVersion(snapshot.ContentHash, pipelines, prompts, schemas)
            {
                Tools = tools,
                Secrets = secrets,
                Official = official,
                Rules = Tevrin.Engine.Runtime.Rules.PackRuleSet.From(rules, official?.DataSources),
                Size = snapshot.Json.Length,
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>A snapshot tool (§4.104: <c>{ key, title, description, inputSchema, method, url, headers, secretNames, tier }</c>).</summary>
    private static UserPackTool ToolOf(JsonElement tool)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var header in tool.GetProperty("headers").EnumerateObject())
        {
            headers[header.Name] = header.Value.GetString() ?? string.Empty;
        }

        return new UserPackTool(
            tool.GetProperty("key").GetString()!,
            tool.GetProperty("title").GetString() ?? string.Empty,
            tool.GetProperty("description").GetString() ?? string.Empty,
            tool.GetProperty("inputSchema").GetRawText(),
            tool.GetProperty("method").GetString()!,
            tool.GetProperty("url").GetString()!,
            headers,
            Tevrin.Engine.Domain.Common.EnumStrings.Parse<ToolTier>(tool.GetProperty("tier").GetString()!));
    }
}

/// <summary>
/// FR-464: loaded user pack versions (singleton), in two size-limited least-recently-used caches (sized by snapshot
/// length, <see cref="DefaultBudget"/> characters each): by engine pack id (drafts compiled for a start or a pipeline
/// list, and stored versions, for their prompts and schemas) and by stored version id (a run's pinned version, so it is
/// read from the database once while it is in use). Every distinct draft state would otherwise be kept forever. A run's
/// resolution loads (or touches) its version before its prompts and schemas are read, so an evicted version is simply
/// read again.
/// </summary>
public sealed class UserPackVersionCache(long budget = UserPackVersionCache.DefaultBudget)
{
    /// <summary>The default budget of each cache: 64 million characters of snapshot.</summary>
    public const long DefaultBudget = 64L * 1024 * 1024;

    private readonly SizedLruCache<string, UserPackVersion> _byPackId = new(budget, StringComparer.Ordinal);
    private readonly SizedLruCache<Guid, UserPackVersion> _byVersionId = new(budget);

    /// <summary>The version whose engine pack id is <paramref name="enginePackId"/>, when cached.</summary>
    public bool TryGet(string enginePackId, out UserPackVersion version) => _byPackId.TryGet(enginePackId, out version);

    /// <summary>The stored version <paramref name="versionId"/>, when cached; it is touched by engine pack id too.</summary>
    public bool TryGet(Guid versionId, out UserPackVersion version)
    {
        if (!_byVersionId.TryGet(versionId, out version))
        {
            return false;
        }

        version = Add(version);
        return true;
    }

    /// <summary>Adds <paramref name="version"/> by engine pack id (the one already cached for a content hash wins: they're
    /// equal), or touches it.</summary>
    public UserPackVersion Add(UserPackVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return _byPackId.GetOrAdd(version.EnginePackId, version, version.Size);
    }

    /// <summary>Remembers that stored version <paramref name="versionId"/> is <paramref name="version"/>.</summary>
    public UserPackVersion Add(Guid versionId, UserPackVersion version)
    {
        var shared = Add(version);
        return _byVersionId.GetOrAdd(versionId, shared, shared.Size);
    }

    /// <summary>The prompt template <paramref name="name"/> of the user pack version <paramref name="enginePackId"/>.</summary>
    public string? PromptOf(string enginePackId, string name) =>
        TryGet(enginePackId, out var version) ? version.Prompts.GetValueOrDefault(name) : null;
}
