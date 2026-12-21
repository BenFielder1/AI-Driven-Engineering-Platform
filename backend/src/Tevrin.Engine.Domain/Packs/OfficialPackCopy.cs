using System.Text.Json;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Pipelines;
using static Tevrin.Engine.Domain.Packs.CanonicalJson;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-624, §4.131 (1.1.0): the pure parts of a project copy of an official pack. Pure.
/// <list type="bullet">
/// <item><see cref="LocalisePrompts"/>: an official pipeline names each agent's prompt by its registry name
/// (<c>&lt;pack&gt;.&lt;agent&gt;</c>, the name of <c>agents/&lt;agent&gt;.md</c>); in a copy the prompt is the copy's own
/// agent, by key, so the copy's pipelines name <c>&lt;agent&gt;</c>. Nothing else in the YAML changes, so the pipeline
/// ids (the copy keeps them, amending §4.105) and every other line stay as the official pack has them.</item>
/// <item><see cref="ContentHash"/>: the official pack's content hash, of its folder's files (paths and text, line
/// endings normalised), so any change Tevrin ships to the pack changes it.</item>
/// </list>
/// </summary>
public static partial class OfficialPackCopy
{
    /// <summary>
    /// <paramref name="yaml"/> with every <c>prompt: &lt;packId&gt;.&lt;agent&gt;</c> whose agent is one of
    /// <paramref name="agentKeys"/> written as <c>prompt: &lt;agent&gt;</c>. Other prompts (another pack's, or an agent the
    /// copy doesn't have) are left as written, so the compiler reports them.
    /// </summary>
    public static string LocalisePrompts(string yaml, string packId, IReadOnlyCollection<string> agentKeys)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        ArgumentException.ThrowIfNullOrEmpty(packId);
        ArgumentNullException.ThrowIfNull(agentKeys);
        var keys = agentKeys as ISet<string> ?? new HashSet<string>(agentKeys, StringComparer.Ordinal);
        return PromptReference().Replace(yaml, m =>
            string.Equals(m.Groups["pack"].Value, packId, StringComparison.Ordinal) && keys.Contains(m.Groups["agent"].Value)
                ? m.Groups["lead"].Value + m.Groups["agent"].Value
                : m.Value);
    }

    /// <summary>
    /// The content hash (lower-case hex SHA-256) of an official pack's folder: the canonical JSON of its files as
    /// <c>[{ path, text }]</c> sorted by path, each text with LF line endings. The order the files are listed in doesn't
    /// matter.
    /// </summary>
    private static readonly JsonSerializerOptions BaseJson = new(JsonSerializerDefaults.Web);

    /// <summary>FR-624: a copy's starting content as JSON, for <c>packs.origin_content</c> (<see cref="ReadBase"/> reads it).</summary>
    public static string WriteBase(UserPackContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return JsonSerializer.Serialize(content, BaseJson);
    }

    /// <summary>FR-624: the starting content <see cref="WriteBase"/> wrote, or <c>null</c> when there is none or it doesn't
    /// read.</summary>
    public static UserPackContent? ReadBase(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<UserPackContent>(json, BaseJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string ContentHash(IReadOnlyList<PackFileText> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var list = files
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .Select(f => (object?)new Obj { ["path"] = f.Path, ["text"] = Artifacts.ContentHash.NormaliseLineEndings(f.Text) })
            .ToList();
        return Artifacts.ContentHash.Compute(Write(list));
    }

    /// <summary><c>prompt:</c> (a whole word: not <c>system_prompt:</c>), then <c>&lt;pack&gt;.&lt;agent&gt;</c>.</summary>
    [GeneratedRegex(@"(?<lead>(?<![A-Za-z0-9_-])prompt:[ \t]*)(?<pack>[a-z][a-z0-9-]*)\.(?<agent>[a-z][a-z0-9_-]*)(?![A-Za-z0-9_.-])", RegexOptions.CultureInvariant)]
    private static partial Regex PromptReference();
}
