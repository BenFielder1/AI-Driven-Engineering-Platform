using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// FR-462 (1.0.0): writes a pack as a <c>.zip</c> that <see cref="PackImportReader"/> reads back to the same components, so
/// a pack built from the export has the same snapshot hash (§4.104). Entries are sorted by path and carry a fixed
/// timestamp, so the same pack always gives the same bytes. Layout: <c>tevrin-pack.yaml</c> (format, title, every
/// template's settings and every pipeline's title), <c>agents/&lt;key&gt;.md</c>, <c>artifacts/&lt;key&gt;.schema.json</c>
/// (json templates with a schema), <c>tools/&lt;key&gt;.tool.json</c> (headers keep their <c>{{secret.NAME}}</c>
/// references: a pack holds no secret value to export), <c>flows/&lt;key&gt;.flow.yaml</c> and
/// <c>pipelines/&lt;key&gt;.pipeline.yaml</c>: a <c>yaml</c> pipeline's text, or a <c>canvas</c> pipeline's compiled
/// definition as canonical JSON (JSON is YAML, and the loader reads it back to the same definition; positions aren't
/// behaviour, and the import lays the canvas out again, FR-459). A canvas pipeline that doesn't compile has no definition,
/// so its document is exported as written, as <c>pipelines/&lt;key&gt;.canvas.json</c> (with its title in the manifest),
/// and imports back in <c>canvas</c> mode: the user's work is kept. Rules (M94) are <c>rules/&lt;key&gt;.rule.yaml</c> with
/// their examples, written by <see cref="RuleFiles"/>. The manifest's <c>secrets:</c> (FR-522, M101) declares each secret's
/// <c>description</c> and <c>provided_by</c>; values are never exported.
/// </summary>
public static class PackExport
{
    /// <summary>The timestamp on every entry.</summary>
    public static DateTimeOffset EntryTime { get; } = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonWriterOptions Indented = new() { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The files of the export, by path (sorted).</summary>
    public static IReadOnlyList<(string Path, string Text)> Files(string title, UserPackContent content)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(content);
        var files = new List<(string Path, string Text)> { (PackArchive.ManifestPath, Manifest(title, content)) };
        files.AddRange(content.Agents.Select(a => ($"agents/{a.Key}.md", Agent(a))));
        files.AddRange(content.Artifacts
            .Where(a => a is { Format: UserPackArtifactFormat.Json, Schema: not null })
            .Select(a => ($"artifacts/{a.Key}{UserPackAgents.SchemaSuffix}", a.Schema!)));
        files.AddRange(content.Tools.Select(t => ($"tools/{t.Key}.tool.json", Tool(t))));
        files.AddRange(content.Rules.Select(r => ($"rules/{r.Key}.rule.yaml", RuleFiles.Write(r))));
        files.AddRange(content.Flows.Select(f => ($"flows/{f.Key}.flow.yaml", Flow(f))));
        files.AddRange(Pipelines(content).Select(p => ($"pipelines/{p.Pipeline.Key}{(p.Document ? ".canvas.json" : ".pipeline.yaml")}", p.Text)));
        return [.. files.OrderBy(f => f.Path, StringComparer.Ordinal)];
    }

    /// <summary>The export as zip bytes.</summary>
    public static byte[] Write(string title, UserPackContent content)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in Files(title, content))
            {
                var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
                entry.LastWriteTime = EntryTime;
                using var stream = entry.Open();
                stream.Write(Utf8.GetBytes(text));
            }
        }

        return buffer.ToArray();
    }

    private static string Manifest(string title, UserPackContent content)
    {
        var yaml = new StringBuilder()
            .Append("# A Tevrin pack (FR-462). Secret values are never exported.\n")
            .Append(CultureInfo.InvariantCulture, $"format: {PackImportReader.ManifestFormat}\n")
            .Append("title: ").Append(PackYaml.Quote(title)).Append('\n');
        if (content.Artifacts.Count > 0)
        {
            yaml.Append("artifacts:\n");
            foreach (var a in content.Artifacts.OrderBy(a => a.Key, StringComparer.Ordinal))
            {
                yaml.Append("  ").Append(PackYaml.Key(a.Key)).Append(":\n")
                    .Append("    title: ").Append(PackYaml.Quote(a.Title)).Append('\n')
                    .Append("    format: ").Append(a.Format.ToWire()).Append('\n')
                    .Append("    approval: ").Append(a.Approval.ToWire()).Append('\n')
                    .Append("    cascade: ").Append(a.Cascade.ToWire()).Append('\n')
                    .Append("    input: ").Append(a.Input ? "true" : "false").Append('\n')
                    .Append("    scope: ").Append(a.Scope.ToWire()).Append('\n');
                if (a.Skeleton is not null)
                {
                    yaml.Append("    skeleton: ").Append(PackYaml.Quote(a.Skeleton)).Append('\n');
                }
            }
        }

        // A compiled canvas carries its title in its definition; a YAML pipeline or a canvas document needs it here.
        var pipelines = Pipelines(content)
            .Where(p => p.Document || p.Pipeline.Mode == UserPackPipelineMode.Yaml)
            .Select(p => p.Pipeline)
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .ToList();
        if (pipelines.Count > 0)
        {
            yaml.Append("pipelines:\n");
            foreach (var p in pipelines)
            {
                yaml.Append("  ").Append(PackYaml.Key(p.Key)).Append(":\n")
                    .Append("    title: ").Append(PackYaml.Quote(p.Title)).Append('\n');
            }
        }

        // FR-522 (M101): each declared secret's description and provider (never its value), so the import has the same hash.
        if (content.Secrets.Count > 0)
        {
            yaml.Append("secrets:\n");
            foreach (var secret in content.Secrets.OrderBy(s => s.Name, StringComparer.Ordinal))
            {
                yaml.Append("  ").Append(PackYaml.Key(secret.Name)).Append(":\n");
                if (secret.Description is not null)
                {
                    yaml.Append("    description: ").Append(PackYaml.Quote(secret.Description)).Append('\n');
                }

                yaml.Append("    provided_by: ").Append(secret.ProvidedBy.ToWire()).Append('\n');
            }
        }

        return yaml.ToString();
    }

    /// <summary>The exported pipelines with their file text (see the class remarks).</summary>
    private static IEnumerable<(UserPackPipeline Pipeline, string Text, bool Document)> Pipelines(UserPackContent content)
    {
        foreach (var pipeline in content.Pipelines)
        {
            if (pipeline is { Mode: UserPackPipelineMode.Yaml, Yaml: not null })
            {
                yield return (pipeline, pipeline.Yaml, false);
            }
            else if (pipeline is { Mode: UserPackPipelineMode.Canvas, Canvas: not null })
            {
                yield return CanvasCompiler.Compile(pipeline.Canvas, content, pipeline.Key, pipeline.Title).Definition is { } definition
                    ? (pipeline, DefinitionHash.CanonicalJson(definition) + "\n", false)
                    : (pipeline, pipeline.Canvas, true);
            }
        }
    }

    private static string Agent(UserPackAgent agent)
    {
        var yaml = new StringBuilder("---\n")
            .Append("title: ").Append(PackYaml.Quote(agent.Title)).Append('\n')
            .Append("description: ").Append(PackYaml.Quote(agent.Description)).Append('\n');
        if (agent.Model is not null)
        {
            yaml.Append("model: ").Append(PackYaml.Quote(agent.Model)).Append('\n');
        }

        if (agent.Provider is { } provider)
        {
            // FR-609: only when set, so an export of a pack without provider choices is unchanged.
            yaml.Append("provider: ").Append(PackYaml.Quote(Tevrin.Engine.Domain.Common.EnumStrings.ToWire(provider))).Append('\n');
        }

        return yaml
            .Append("tools: [").Append(string.Join(", ", agent.Tools.Select(PackYaml.Quote))).Append("]\n")
            .Append(CultureInfo.InvariantCulture, $"prompt_version: {agent.PromptVersion}\n")
            .Append("---\n")
            .Append(agent.Prompt)
            .ToString();
    }

    private static string Flow(UserPackFlow flow)
    {
        var yaml = new StringBuilder()
            .Append("title: ").Append(PackYaml.Quote(flow.Title)).Append('\n')
            .Append("kind: ").Append(flow.Kind.ToWire()).Append('\n');
        using var config = JsonDocument.Parse(flow.Config);
        if (config.RootElement.ValueKind == JsonValueKind.Object && config.RootElement.EnumerateObject().Any())
        {
            yaml.Append("config:\n");
            PackYaml.AppendMapping(yaml, config.RootElement, 2);
        }
        else
        {
            yaml.Append("config: {}\n");
        }

        return yaml.ToString();
    }

    private static string Tool(UserPackTool tool)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, Indented))
        {
            writer.WriteStartObject();
            writer.WriteString("title", tool.Title);
            writer.WriteString("description", tool.Description);
            writer.WritePropertyName("inputSchema");
            try
            {
                using var schema = JsonDocument.Parse(tool.InputSchema);
                schema.RootElement.WriteTo(writer);
            }
            catch (JsonException)
            {
                writer.WriteStringValue(tool.InputSchema);
            }

            writer.WriteString("method", tool.Method);
            writer.WriteString("url", tool.Url);
            writer.WriteStartObject("headers");
            foreach (var (name, value) in tool.Headers.OrderBy(h => h.Key, StringComparer.Ordinal))
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
            writer.WriteString("tier", tool.Tier.ToWire());
            writer.WriteEndObject();
        }

        return Utf8.GetString(buffer.ToArray()) + "\n";
    }
}
