using Tevrin.Engine.Domain.Artifacts;
using static Tevrin.Engine.Domain.Packs.CanonicalJson;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>FR-624, §4.131 (1.1.0): how one component of a project copy differs from its origin.</summary>
public enum PackComponentChange
{
    /// <summary>The copy has it; the origin doesn't.</summary>
    Added = 0,

    /// <summary>Both have it, with different content.</summary>
    Changed = 1,

    /// <summary>The origin has it; the copy doesn't.</summary>
    Removed = 2,
}

/// <summary>FR-624: one component that differs: its kind, its key and how.</summary>
public sealed record PackComponentDifference(PackComponentKind Kind, string Key, PackComponentChange Change);

/// <summary>FR-624: one secret declaration that differs: its name and how.</summary>
public sealed record PackSecretDifference(string Name, PackComponentChange Change);

/// <summary>
/// FR-624, §4.131 (1.1.0): the differences between a project copy and its origin, by component. Pure. Two components
/// with the same key are the same when what they do is the same: stored JSON (schemas, rule definitions and examples,
/// flow configs, canvas documents) is compared in its canonical form, and text with its line endings normalised, so a
/// round trip through <c>jsonb</c> or a different editor is no difference. An agent's prompt version isn't compared (it
/// follows the prompt). Listed by kind (agents, artefact templates, tools, rules, flows, pipelines), then key.
/// </summary>
public static class PackCopyDiff
{
    public static IReadOnlyList<PackComponentDifference> Compare(UserPackContent origin, UserPackContent copy)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(copy);
        var differences = new List<PackComponentDifference>();
        Add(differences, PackComponentKind.Agent, origin.Agents, copy.Agents, a => a.Key, Agent);
        Add(differences, PackComponentKind.ArtifactTemplate, origin.Artifacts, copy.Artifacts, a => a.Key, Artifact);
        Add(differences, PackComponentKind.Tool, origin.Tools, copy.Tools, t => t.Key, Tool);
        Add(differences, PackComponentKind.Rule, origin.Rules, copy.Rules, r => r.Key, Rule);
        Add(differences, PackComponentKind.Flow, origin.Flows, copy.Flows, f => f.Key, Flow);
        Add(differences, PackComponentKind.Pipeline, origin.Pipelines, copy.Pipelines, p => p.Key, Pipeline);
        return differences;
    }

    /// <summary>
    /// FR-624: how the secret declarations differ (by name): a description, who provides it or the hosts its value may be
    /// sent to. <paramref name="hostsBefore"/> and <paramref name="hostsAfter"/> are the confirmed hosts by name (none for
    /// a declaration with no row, e.g. an official pack's). Names in order.
    /// </summary>
    public static IReadOnlyList<PackSecretDifference> CompareSecrets(
        IReadOnlyList<UserPackSecret> before,
        IReadOnlyList<UserPackSecret> after,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? hostsBefore = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? hostsAfter = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        Obj Of(UserPackSecret s, IReadOnlyDictionary<string, IReadOnlyList<string>>? hosts) => new()
        {
            ["description"] = string.IsNullOrEmpty(s.Description) ? null : Text(s.Description),
            ["providedBy"] = (int)s.ProvidedBy,
            ["hosts"] = (hosts?.GetValueOrDefault(s.Name) ?? []).Order(StringComparer.Ordinal).Select(h => (object?)h).ToList(),
        };
        var was = before.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Write(Of(g.First(), hostsBefore)), StringComparer.Ordinal);
        var now = after.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Write(Of(g.First(), hostsAfter)), StringComparer.Ordinal);
        var differences = new List<PackSecretDifference>();
        foreach (var name in was.Keys.Union(now.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            PackComponentChange? change = (was.TryGetValue(name, out var a), now.TryGetValue(name, out var b)) switch
            {
                (false, true) => PackComponentChange.Added,
                (true, false) => PackComponentChange.Removed,
                _ => string.Equals(a, b, StringComparison.Ordinal) ? null : PackComponentChange.Changed,
            };
            if (change is { } changed)
            {
                differences.Add(new PackSecretDifference(name, changed));
            }
        }

        return differences;
    }

    private static void Add<T>(
        List<PackComponentDifference> differences,
        PackComponentKind kind,
        IReadOnlyList<T> origin,
        IReadOnlyList<T> copy,
        Func<T, string> keyOf,
        Func<T, Obj> contentOf)
    {
        var before = origin.GroupBy(keyOf, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Write(contentOf(g.First())), StringComparer.Ordinal);
        var after = copy.GroupBy(keyOf, StringComparer.Ordinal).ToDictionary(g => g.Key, g => Write(contentOf(g.First())), StringComparer.Ordinal);
        foreach (var key in before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var change = (before.TryGetValue(key, out var was), after.TryGetValue(key, out var now)) switch
            {
                (false, true) => PackComponentChange.Added,
                (true, false) => PackComponentChange.Removed,
                _ => string.Equals(was, now, StringComparison.Ordinal) ? (PackComponentChange?)null : PackComponentChange.Changed,
            };
            if (change is { } changed)
            {
                differences.Add(new PackComponentDifference(kind, key, changed));
            }
        }
    }

    private static Obj Agent(UserPackAgent a) => new()
    {
        ["title"] = a.Title,
        ["description"] = Text(a.Description),
        ["prompt"] = Text(a.Prompt),
        ["model"] = a.Model,
        ["provider"] = a.Provider?.ToString(),
        ["tools"] = a.Tools.Select(t => (object?)t).ToList(),
    };

    private static Obj Artifact(UserPackArtifactTemplate a) => new()
    {
        ["title"] = a.Title,
        ["format"] = (int)a.Format,
        ["schema"] = Parsed(a.Schema),
        ["skeleton"] = Text(a.Skeleton),
        ["approval"] = (int)a.Approval,
        ["cascade"] = (int)a.Cascade,
        ["input"] = a.Input,
        ["scope"] = (int)a.Scope,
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
            ["title"] = t.Title,
            ["description"] = Text(t.Description),
            ["inputSchema"] = Parsed(t.InputSchema),
            ["method"] = t.Method.ToUpperInvariant(),
            ["url"] = t.Url,
            ["headers"] = headers,
            ["tier"] = (int)t.Tier,
        };
    }

    private static Obj Rule(UserPackRule r) => new()
    {
        ["type"] = (int)r.Type,
        ["title"] = r.Title,
        ["definition"] = Parsed(r.Definition),
        ["examples"] = Parsed(string.IsNullOrWhiteSpace(r.Examples) ? "[]" : r.Examples),
    };

    private static Obj Flow(UserPackFlow f) => new()
    {
        ["title"] = f.Title,
        ["kind"] = (int)f.Kind,
        ["config"] = Parsed(f.Config),
    };

    private static Obj Pipeline(UserPackPipeline p) => new()
    {
        ["title"] = p.Title,
        ["mode"] = (int)p.Mode,
        ["yaml"] = Text(p.Yaml),
        ["canvas"] = Parsed(p.Canvas),
    };

    private static string? Text(string? text) => text is null ? null : ContentHash.NormaliseLineEndings(text);
}
