using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-623: what a pack folder registers, as read by the import reader: each definition, schema, prompt template
/// and rule file by its registry name, in the folder's order.</summary>
public sealed record PackFolderContent(
    IReadOnlyList<KeyValuePair<string, string>> Definitions,
    IReadOnlyList<KeyValuePair<string, string>> Schemas,
    IReadOnlyList<KeyValuePair<string, string>> Prompts,
    IReadOnlyList<KeyValuePair<string, string>> Rules);

/// <summary>
/// FR-623 (1.1.0): reads a pack folder in the 1.0.0 import format (an official pack's embedded folder) with the user
/// packs' reader: <see cref="PackArchive.ReadFolder"/> checks the paths as a zip's, then <see cref="PackImportReader"/>
/// reads every file, so there is one reader for official and user packs. The folder's files become registry entries:
/// <list type="bullet">
/// <item><c>pipelines/&lt;key&gt;.pipeline.yaml</c>: the definition <c>&lt;key&gt;.pipeline.yaml</c>, its YAML byte for byte
/// (a canvas document isn't an official pipeline).</item>
/// <item><c>artifacts/&lt;key&gt;.schema.json</c>: the schema <c>&lt;key&gt;.schema.json</c>, byte for byte.</item>
/// <item><c>agents/&lt;key&gt;.md</c>: the prompt template <c>&lt;pack&gt;.&lt;key&gt;</c>: front matter with
/// <c>version</c> (the agent's <c>prompt_version</c>, else 1) and, when the agent file names its <c>key</c>,
/// <c>agent</c>, then the prompt byte for byte.</item>
/// <item><c>rules/&lt;key&gt;.rule.yaml</c>: the rule file, byte for byte.</item>
/// </list>
/// The manifest's artefact settings and pipeline titles are what a copy of the pack starts with; the pipelines declare
/// their own. Tools, flows and secret declarations are a user pack's (an official pack's tools are compiled and
/// registered by name), and an agent file's <c>model</c>, <c>provider</c> and <c>tools</c> would be dropped (the prompt
/// template keeps only its version, agent and prompt; the pipelines give the model and tools), so a folder with any of
/// them is a problem, as is any problem the reader reports.
/// </summary>
public static class PackFolderReader
{
    /// <summary>The folder's files read as an import (the reader's problems included).</summary>
    public static PackImport Read(IReadOnlyList<PackFileText> files) => PackImportReader.Read(PackArchive.ReadFolder(files));

    /// <summary>The registry entries of pack <paramref name="packId"/>'s <paramref name="files"/>; throws with every
    /// problem when the folder doesn't read cleanly (a programming error in an official pack).</summary>
    public static PackFolderContent Load(string packId, IReadOnlyList<PackFileText> files)
    {
        ArgumentException.ThrowIfNullOrEmpty(packId);
        ArgumentNullException.ThrowIfNull(files);
        var import = Read(files);
        var problems = import.Problems.Select(p => $"{p.Path}: {p.Message}")
            .Concat(import.Pipelines.Where(p => p.Canvas is not null).Select(p => $"{p.Path}: an official pipeline is YAML."))
            .Concat(import.Agents.Where(a => a.Model is not null || a.Provider is not null || a.Tools.Count > 0)
                .Select(a => $"{a.Path}: an official agent's model, provider and tools are its pipelines', not its agent file's."))
            .Concat(import.Tools.Select(t => $"{t.Path}: an official pack's tools are compiled, not files."))
            .Concat(import.Flows.Select(f => $"{f.Path}: an official pack has no flow files."))
            .Concat(import.Secrets.Select(s => $"{PackArchive.ManifestPath}: secrets.{s.Name}: an official pack's secrets are the host's settings."))
            .ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"Pack '{packId}' doesn't read as a pack folder: {string.Join(" ", problems)}");
        }

        var text = files.ToDictionary(f => f.Path, f => f.Text, StringComparer.Ordinal);
        return new PackFolderContent(
            [.. import.Pipelines.Select(p => Entry(p.Key + EmbeddedPack.PipelineExtension, p.Yaml))],
            [.. import.Templates.Where(t => t.Schema is not null).Select(t => Entry(t.Key + EmbeddedPack.SchemaExtension, t.Schema!))],
            [.. import.Agents.Select(a => Entry(packId + "." + a.Key, PromptTemplate(a)))],
            [.. import.Rules.Select(r => Entry(r.Key + EmbeddedPack.RuleExtension, text[r.Path]))]);
    }

    /// <summary>An official agent's prompt template source: its version, its agent when the file names its key, then
    /// the prompt as written.</summary>
    public static string PromptTemplate(ImportedAgent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        var bound = agent.DeclaresKey ? $"agent: {agent.Key}\n" : string.Empty;
        return $"---\nversion: {agent.PromptVersion ?? 1}\n{bound}---\n{agent.Prompt}";
    }

    private static KeyValuePair<string, string> Entry(string name, string value) => new(name, value);
}
