using System.Collections.Concurrent;
using System.Text.Json;
using Json.Schema;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Agents;

/// <summary>
/// FR-279, FR-296: validates an artifact's JSON content against its pack schema. Each pack's schemas are built once, in
/// one private registry under <c>https://schemas.tevrin.invalid/&lt;pack&gt;/</c>, so refs between a pack's own files
/// resolve and nothing is fetched (singleton).
/// </summary>
public sealed class ArtifactSchemas(PipelineRegistry registry, Packs.UserPackVersionCache? userPacks = null)
{
    /// <summary>FR-464: the budget of the built user pack schemas, in characters of schema source.</summary>
    public const long UserPackSchemaBudget = 16L * 1024 * 1024;

    // The official packs are a fixed set; user pack versions grow with every draft, so theirs are size-limited.
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, JsonSchema>> _byPack = new(StringComparer.Ordinal);
    private readonly Packs.SizedLruCache<string, IReadOnlyDictionary<string, JsonSchema>> _byUserPack = new(UserPackSchemaBudget, StringComparer.Ordinal);

    /// <summary>The schema errors of <paramref name="content"/> against <paramref name="schemaName"/> of pack
    /// <paramref name="packId"/>; empty when valid. Content that isn't JSON is one error at <c>/</c>.</summary>
    public IReadOnlyList<SchemaFinding> Validate(string packId, string schemaName, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!SchemasOf(packId).TryGetValue(schemaName, out var schema))
        {
            throw new InvalidOperationException($"Pack '{packId}' has no usable schema '{schemaName}'.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(content);
        }
        catch (JsonException ex)
        {
            return [new SchemaFinding("/", $"The output is not valid JSON ({ex.Message})")];
        }

        using (document)
        {
            var results = schema.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
            if (results.IsValid)
            {
                return [];
            }

            var findings = (results.Details ?? [])
                .Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Values.Select(m => new SchemaFinding(Pointer(d.InstanceLocation.ToString()), m)))
                .Distinct()
                .ToList();
            return findings.Count > 0 ? findings : [new SchemaFinding("/", "The output does not match the schema.")];
        }
    }

    private static string Pointer(string location) => string.IsNullOrEmpty(location) ? "/" : location;

    /// <summary>FR-464: a user pack version's schemas come from its snapshot (<see cref="Packs.UserPackVersionCache"/>; its
    /// engine pack id names its content, so they are built once); an official pack's from its registration.</summary>
    private IReadOnlyDictionary<string, JsonSchema> SchemasOf(string packId)
    {
        if (Tevrin.Engine.Domain.Packs.UserPackIds.IsUserPack(packId))
        {
            if (userPacks is null || !userPacks.TryGet(packId, out var version))
            {
                // Not cached: the version is loaded (by the run's resolution) before its schemas are used.
                return new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
            }

            if (_byUserPack.TryGet(packId, out var cached))
            {
                return cached;
            }

            return _byUserPack.GetOrAdd(packId, Build(packId, version.Schemas), version.Schemas.Values.Sum(v => (long)v.Length));
        }

        return _byPack.GetOrAdd(packId, id => Build(id, registry.Packs.FirstOrDefault(p => p.PackId == id)?.Schemas ?? new Dictionary<string, string>()));
    }

    /// <summary>Builds every schema of the pack; one that refers to another not built yet is retried after it.</summary>
    private static Dictionary<string, JsonSchema> Build(string packId, IReadOnlyDictionary<string, string> sources)
    {
        var schemaRegistry = new SchemaRegistry();
        var built = new Dictionary<string, JsonSchema>(StringComparer.Ordinal);
        var pending = sources.Keys.ToList();
        var progress = true;
        while (pending.Count > 0 && progress)
        {
            progress = false;
            foreach (var name in pending.ToList())
            {
                try
                {
                    using var json = JsonDocument.Parse(sources[name]);
                    var baseUri = new Uri($"https://schemas.tevrin.invalid/{packId}/{name}");
                    built[name] = JsonSchema.Build(json.RootElement.Clone(), new BuildOptions { SchemaRegistry = schemaRegistry }, baseUri);
                    pending.Remove(name);
                    progress = true;
                }
                catch (Exception ex) when (ex is JsonSchemaException or JsonException or InvalidOperationException or ArgumentException or RefResolutionException)
                {
                    // An unresolved ref to a schema built later in this pass; the registry rejects invalid schemas at load.
                }
            }
        }

        return built;
    }
}
