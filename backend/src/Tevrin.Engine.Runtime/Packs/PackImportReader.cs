using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-453: an agent read from <c>agents/&lt;key&gt;.md</c>. <see cref="PromptVersion"/> is the front matter's
/// <c>prompt_version</c>, or <c>null</c>.</summary>
public sealed record ImportedAgent(
    string Path, string Key, string Title, string Description, string Prompt, int? PromptVersion, string? Model, IReadOnlyList<string> Tools);

/// <summary>FR-454: a template's settings from the manifest's <c>artifacts:</c> entry.</summary>
public sealed record ImportedTemplateMeta(
    string Title, UserPackArtifactFormat Format, string? Skeleton, ArtifactApproval Approval, CascadeMode Cascade, bool Input, ArtifactScope Scope);

/// <summary>FR-454: a template from the manifest (<see cref="Meta"/>) and/or <c>artifacts/&lt;key&gt;.schema.json</c>
/// (<see cref="Schema"/>, with its <c>title</c> keyword as <see cref="SchemaTitle"/>).</summary>
public sealed record ImportedTemplate(string Path, string Key, ImportedTemplateMeta? Meta, string? Schema, string? SchemaTitle);

/// <summary>FR-458: a flow read from <c>flows/&lt;key&gt;.flow.yaml</c>; <see cref="Config"/> is its settings as JSON.</summary>
public sealed record ImportedFlow(string Path, string Key, string Title, UserPackFlowKind Kind, string Config);

/// <summary>FR-459: a pipeline from <c>pipelines/&lt;key&gt;.pipeline.yaml</c> (<see cref="Yaml"/>), or a canvas document
/// from <c>pipelines/&lt;key&gt;.canvas.json</c> (<see cref="Canvas"/>, imported in <c>canvas</c> mode as written;
/// <see cref="Yaml"/> is then empty). <see cref="Title"/> is the manifest's, else the YAML's <c>title:</c>, else
/// <c>null</c>.</summary>
public sealed record ImportedPipeline(string Path, string Key, string? Title, string Yaml, string? Canvas = null);

/// <summary>FR-455 (M91): an HTTP tool read from <c>tools/&lt;key&gt;.tool.json</c> (no secret values: headers name secrets
/// as <c>{{secret.NAME}}</c>). <see cref="Tier"/> is <c>null</c> when the file gives none (the method's minimum).</summary>
public sealed record ImportedTool(
    string Path,
    string Key,
    string Title,
    string Description,
    string InputSchema,
    string Method,
    string Url,
    IReadOnlyDictionary<string, string> Headers,
    ToolTier? Tier);

/// <summary>The components an upload holds and every problem reading them.</summary>
public sealed record PackImport(
    IReadOnlyList<ImportedAgent> Agents,
    IReadOnlyList<ImportedTemplate> Templates,
    IReadOnlyList<ImportedFlow> Flows,
    IReadOnlyList<ImportedPipeline> Pipelines,
    IReadOnlyList<PackImportProblem> Problems)
{
    /// <summary>FR-455 (M91): the upload's tools.</summary>
    public IReadOnlyList<ImportedTool> Tools { get; init; } = [];

    public bool IsEmpty => Agents.Count + Templates.Count + Tools.Count + Flows.Count + Pipelines.Count == 0;
}

/// <summary>
/// FR-453, FR-454, FR-458, FR-459, FR-462 (1.0.0): reads pack files (<see cref="PackArchive"/>) into components. Pure. The
/// formats are the export's (<see cref="PackExport"/>):
/// <list type="bullet">
/// <item><c>tevrin-pack.yaml</c>: <c>format: 1</c>, <c>title</c> (not imported: the pack keeps its own), <c>artifacts:</c>
/// each template's <c>title</c>, <c>format</c>, <c>approval</c>, <c>cascade</c>, <c>input</c>, <c>scope</c> and
/// <c>skeleton</c>, and <c>pipelines:</c> each pipeline's <c>title</c>.</item>
/// <item><c>agents/&lt;key&gt;.md</c>: front matter (<c>title</c>, <c>description</c>, <c>model</c>, <c>tools</c>,
/// <c>prompt_version</c>, and optionally <c>key</c>, which must match the file name) between <c>---</c> lines; the body is
/// the prompt, byte for byte.</item>
/// <item><c>artifacts/&lt;key&gt;.schema.json</c>: a <c>json</c> template's JSON Schema; the key is the file name (not
/// <c>$id</c> or <c>title</c>).</item>
/// <item><c>flows/&lt;key&gt;.flow.yaml</c>: <c>title</c>, <c>kind</c> and <c>config</c>.</item>
/// <item><c>pipelines/&lt;key&gt;.pipeline.yaml</c>: the pipeline's YAML (<c>canvas</c> mode when the canvas can express
/// it, else <c>yaml</c> mode). <c>pipelines/&lt;key&gt;.canvas.json</c>: a canvas document, stored as written
/// (<c>canvas</c> mode); one key has one of the two.</item>
/// <item><c>tools/&lt;key&gt;.tool.json</c> (M91): <c>title</c>, <c>description</c>, <c>inputSchema</c>, <c>method</c>,
/// <c>url</c>, <c>headers</c> and <c>tier</c>, with no secret values (a header names a secret as
/// <c>{{secret.NAME}}</c>).</item>
/// <item><c>rules/*.rule.yaml</c> are refused until rules (PR 4) can be saved.</item>
/// </list>
/// Every problem is reported, at its file, prefixed by the field it is about.
/// </summary>
public static class PackImportReader
{
    /// <summary>The manifest format this version reads and writes.</summary>
    public const int ManifestFormat = 1;

    public static PackImport Read(PackFileSet files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var problems = new List<PackImportProblem>(files.Problems);
        var manifest = files.Files.Where(f => f.Kind == PackFileKind.Manifest).ToList();
        var (metas, pipelineTitles) = manifest.Count == 1 ? Manifest(manifest[0], problems) : ([], []);

        var agents = new List<ImportedAgent>();
        var schemas = new Dictionary<string, (string Path, string Schema, string? Title)>(StringComparer.Ordinal);
        var flows = new List<ImportedFlow>();
        var pipelines = new List<ImportedPipeline>();
        var tools = new List<ImportedTool>();
        var keys = new HashSet<(PackFileKind, string)>();
        foreach (var file in files.Files.Where(f => f.Kind != PackFileKind.Manifest))
        {
            // A pipeline's YAML and its canvas document share the pipeline's key.
            if (!keys.Add((file.Kind == PackFileKind.Canvas ? PackFileKind.Pipeline : file.Kind, file.Key)))
            {
                problems.Add(new PackImportProblem(file.Path, $"'{file.Key}' is in the upload twice."));
                continue;
            }

            var kind = file.Kind switch
            {
                PackFileKind.Agent => PackComponentKind.Agent,
                PackFileKind.Artifact => PackComponentKind.ArtifactTemplate,
                PackFileKind.Flow => PackComponentKind.Flow,
                PackFileKind.Pipeline or PackFileKind.Canvas => PackComponentKind.Pipeline,
                PackFileKind.Tool => PackComponentKind.Tool,
                _ => PackComponentKind.Rule,
            };
            if (file.Kind == PackFileKind.Rule)
            {
                problems.Add(new PackImportProblem(file.Path, "Rules can't be imported yet; they arrive with pack rules. Remove this file."));
                continue;
            }

            if (PackKeys.CheckKey(kind, file.Key) is { } badKey)
            {
                problems.Add(new PackImportProblem(file.Path, $"The file name '{file.Key}' isn't a valid key. {badKey.Message}"));
                continue;
            }

            var fields = new Fields(file.Path, problems);
            switch (file.Kind)
            {
                case PackFileKind.Agent when Agent(file, fields) is { } agent:
                    agents.Add(agent);
                    break;
                case PackFileKind.Artifact when Schema(file, fields) is { } schema:
                    schemas[file.Key] = schema;
                    break;
                case PackFileKind.Flow when Flow(file, fields) is { } flow:
                    flows.Add(flow);
                    break;
                case PackFileKind.Tool when Tool(file, fields) is { } tool:
                    tools.Add(tool);
                    break;
                case PackFileKind.Pipeline when Pipeline(file, fields, pipelineTitles.GetValueOrDefault(file.Key)) is { } pipeline:
                    pipelines.Add(pipeline);
                    break;
                case PackFileKind.Canvas when CanvasPipeline(file, fields, pipelineTitles.GetValueOrDefault(file.Key)) is { } canvas:
                    pipelines.Add(canvas);
                    break;
            }
        }

        var templates = metas.Keys.Union(schemas.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(key =>
            {
                var hasSchema = schemas.TryGetValue(key, out var schema);
                return new ImportedTemplate(hasSchema ? schema.Path : PackArchive.ManifestPath, key, metas.GetValueOrDefault(key), hasSchema ? schema.Schema : null, hasSchema ? schema.Title : null);
            })
            .ToList();
        return new PackImport(agents, templates, flows, pipelines, problems) { Tools = tools };
    }

    /// <summary>Splits a Markdown file into its front matter (the YAML between the first two <c>---</c> lines) and body;
    /// <c>null</c> when it doesn't start with front matter.</summary>
    public static (string FrontMatter, string Body)? SplitFrontMatter(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var firstEnd = text.IndexOf('\n', StringComparison.Ordinal);
        if (firstEnd < 0 || text[..firstEnd].TrimEnd('\r') != "---")
        {
            return null;
        }

        var position = firstEnd + 1;
        while (position <= text.Length)
        {
            var lineEnd = text.IndexOf('\n', position);
            var line = lineEnd < 0 ? text[position..] : text[position..lineEnd];
            if (line.TrimEnd('\r') == "---")
            {
                return (text[(firstEnd + 1)..position], lineEnd < 0 ? string.Empty : text[(lineEnd + 1)..]);
            }

            if (lineEnd < 0)
            {
                break;
            }

            position = lineEnd + 1;
        }

        return null;
    }

    private static ImportedAgent? Agent(PackFile file, Fields fields)
    {
        if (SplitFrontMatter(file.Text) is not { } split)
        {
            fields.Problem(null, "An agent file starts with front matter between '---' lines (title, description, model, tools), then the prompt.");
            return null;
        }

        var root = fields.Mapping(split.FrontMatter, allowEmpty: true);
        if (root is not { } front)
        {
            return null;
        }

        fields.Known(front, null, "key", "title", "description", "model", "tools", "prompt_version");
        if (fields.Text(front, "key") is { } key && key != file.Key)
        {
            fields.Problem("key", $"The key '{key}' doesn't match the file name '{file.Key}'.");
        }

        var title = fields.Text(front, "title") ?? file.Key;
        var description = fields.Text(front, "description") ?? string.Empty;
        var model = fields.Text(front, "model");
        var tools = fields.TextList(front, "tools") ?? [];
        var version = fields.Int(front, "prompt_version", 1, int.MaxValue);
        if (string.IsNullOrWhiteSpace(split.Body))
        {
            fields.Problem("prompt", "The prompt (the text after the front matter) is empty.");
        }

        return fields.Failed ? null : new ImportedAgent(file.Path, file.Key, title, description, split.Body, version, model, tools);
    }

    private static (string Path, string Schema, string? Title)? Schema(PackFile file, Fields fields)
    {
        try
        {
            using var document = JsonDocument.Parse(file.Text);
            var title = document.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString()
                    : null;
            return (file.Path, file.Text, title);
        }
        catch (JsonException ex)
        {
            fields.Problem(null, $"The schema isn't JSON: {ex.Message}");
            return null;
        }
    }

    private static ImportedFlow? Flow(PackFile file, Fields fields)
    {
        if (fields.Mapping(file.Text, allowEmpty: false) is not { } root)
        {
            return null;
        }

        fields.Known(root, null, "key", "title", "kind", "config");
        if (fields.Text(root, "key") is { } key && key != file.Key)
        {
            fields.Problem("key", $"The key '{key}' doesn't match the file name '{file.Key}'.");
        }

        var title = fields.Text(root, "title") ?? file.Key;
        var kindText = fields.Text(root, "kind");
        UserPackFlowKind kind = default;
        if (kindText is null || !EnumStrings.TryParse(kindText, out kind))
        {
            fields.Problem("kind", $"Use one of {string.Join(", ", EnumStrings.Values<UserPackFlowKind>())}.");
        }

        var config = root.TryGetProperty("config", out var c) && c.ValueKind != JsonValueKind.Null ? c : (JsonElement?)null;
        if (config is { ValueKind: not JsonValueKind.Object })
        {
            fields.Problem("config", "A flow's settings are a mapping.");
        }

        return fields.Failed ? null : new ImportedFlow(file.Path, file.Key, title, kind, config?.GetRawText() ?? "{}");
    }

    /// <summary>FR-455: a tool file is a JSON object (the export's shape); the key is the file name.</summary>
    private static ImportedTool? Tool(PackFile file, Fields fields)
    {
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(file.Text);
            root = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            fields.Problem(null, $"The tool isn't JSON: {ex.Message}");
            return null;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            fields.Problem(null, "A tool file is a JSON object (title, description, inputSchema, method, url, headers, tier).");
            return null;
        }

        fields.Known(root, null, "key", "title", "description", "inputSchema", "method", "url", "headers", "tier");
        if (fields.Text(root, "key") is { } key && key != file.Key)
        {
            fields.Problem("key", $"The key '{key}' doesn't match the file name '{file.Key}'.");
        }

        var schema = root.TryGetProperty("inputSchema", out var s) && s.ValueKind != JsonValueKind.Null ? s.GetRawText() : string.Empty;
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("headers", out var h) && h.ValueKind != JsonValueKind.Null)
        {
            if (h.ValueKind != JsonValueKind.Object || h.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.String))
            {
                fields.Problem("headers", "Give the headers as an object of text values.");
            }
            else
            {
                foreach (var header in h.EnumerateObject())
                {
                    headers[header.Name] = header.Value.GetString()!;
                }
            }
        }

        ToolTier? tier = null;
        if (fields.Text(root, "tier") is { } tierText)
        {
            if (EnumStrings.TryParse<ToolTier>(tierText, out var parsed))
            {
                tier = parsed;
            }
            else
            {
                fields.Problem("tier", $"Use one of {string.Join(", ", EnumStrings.Values<ToolTier>())}.");
            }
        }

        var title = fields.Text(root, "title") ?? file.Key;
        var description = fields.Text(root, "description") ?? string.Empty;
        var method = (fields.Text(root, "method") ?? string.Empty).Trim().ToUpperInvariant();
        var url = fields.Text(root, "url") ?? string.Empty;
        return fields.Failed ? null : new ImportedTool(file.Path, file.Key, title, description, schema, method, url, headers, tier);
    }

    private static ImportedPipeline? Pipeline(PackFile file, Fields fields, string? manifestTitle)
    {
        var (root, problem) = PackYaml.Read(file.Text);
        if (problem is not null)
        {
            fields.Problem(null, problem);
            return null;
        }

        var title = manifestTitle
            ?? (root is { ValueKind: JsonValueKind.Object } map && map.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null);
        return new ImportedPipeline(file.Path, file.Key, title, file.Text);
    }

    private static ImportedPipeline? CanvasPipeline(PackFile file, Fields fields, string? manifestTitle)
    {
        try
        {
            using var document = JsonDocument.Parse(file.Text);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return new ImportedPipeline(file.Path, file.Key, manifestTitle, string.Empty, file.Text);
            }
        }
        catch (JsonException)
        {
            // Reported below.
        }

        fields.Problem(null, "A canvas document is a JSON object: { nodes, edges }.");
        return null;
    }

    private static (Dictionary<string, ImportedTemplateMeta> Metas, Dictionary<string, string> PipelineTitles) Manifest(PackFile file, List<PackImportProblem> problems)
    {
        var metas = new Dictionary<string, ImportedTemplateMeta>(StringComparer.Ordinal);
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        var fields = new Fields(file.Path, problems);
        if (fields.Mapping(file.Text, allowEmpty: false) is not { } root)
        {
            return (metas, titles);
        }

        fields.Known(root, null, "format", "title", "artifacts", "pipelines");
        if (fields.Int(root, "format", 1, int.MaxValue) is { } format && format != ManifestFormat)
        {
            fields.Problem("format", $"This is a format {format} pack; Tevrin reads format {ManifestFormat}.");
        }

        foreach (var (key, entry) in fields.Entries(root, "artifacts"))
        {
            var at = $"artifacts.{key}";
            if (PackKeys.CheckKey(PackComponentKind.ArtifactTemplate, key) is { } badKey)
            {
                fields.Problem(at, badKey.Message);
                continue;
            }

            fields.Known(entry, at, "title", "format", "approval", "cascade", "input", "scope", "skeleton");
            var meta = new ImportedTemplateMeta(
                fields.Text(entry, "title", at) ?? key,
                fields.Enum(entry, "format", at, UserPackArtifactFormat.Json, required: true),
                fields.Text(entry, "skeleton", at),
                fields.Enum(entry, "approval", at, ArtifactApproval.Required),
                fields.Enum(entry, "cascade", at, CascadeMode.Downstream),
                fields.Bool(entry, "input", at) ?? false,
                fields.Enum(entry, "scope", at, ArtifactScope.Run));
            metas[key] = meta;
        }

        foreach (var (key, entry) in fields.Entries(root, "pipelines"))
        {
            var at = $"pipelines.{key}";
            fields.Known(entry, at, "title");
            if (fields.Text(entry, "title", at) is { } title)
            {
                titles[key] = title;
            }
        }

        return (metas, titles);
    }

    /// <summary>Reads typed fields of a pack file's YAML or JSON, recording each problem at the file.</summary>
    private sealed class Fields
    {
        private readonly string _path;
        private readonly List<PackImportProblem> _problems;
        private readonly int _start;

        public Fields(string path, List<PackImportProblem> problems)
        {
            _path = path;
            _problems = problems;
            _start = problems.Count;
        }

        public bool Failed => _problems.Count > _start;

        public void Problem(string? field, string message) =>
            _problems.Add(new PackImportProblem(_path, field is null ? message : $"{field}: {message}"));

        public JsonElement? Mapping(string yaml, bool allowEmpty)
        {
            if (allowEmpty && string.IsNullOrWhiteSpace(yaml))
            {
                using var empty = JsonDocument.Parse("{}");
                return empty.RootElement.Clone();
            }

            var (root, problem) = PackYaml.Read(yaml);
            if (problem is not null)
            {
                Problem(null, problem);
                return null;
            }

            if (root is not { ValueKind: JsonValueKind.Object } map)
            {
                Problem(null, "The YAML must be a mapping.");
                return null;
            }

            return map;
        }

        public void Known(JsonElement obj, string? at, params string[] names)
        {
            foreach (var property in obj.EnumerateObject().Where(p => !names.Contains(p.Name, StringComparer.Ordinal)))
            {
                Problem(Join(at, property.Name), $"'{property.Name}' isn't a setting here.");
            }
        }

        public IEnumerable<(string Key, JsonElement Entry)> Entries(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                yield break;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                Problem(name, "Give a mapping by key.");
                yield break;
            }

            foreach (var property in value.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    yield return (property.Name, property.Value);
                }
                else
                {
                    Problem($"{name}.{property.Name}", "Give a mapping of settings.");
                }
            }
        }

        /// <summary>A text field: a string, or a number or boolean as written.</summary>
        public string? Text(JsonElement obj, string name, string? at = null)
        {
            if (!obj.TryGetProperty(name, out var value))
            {
                return null;
            }

            switch (value.ValueKind)
            {
                case JsonValueKind.Null:
                    return null;
                case JsonValueKind.String:
                    return value.GetString();
                case JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False:
                    return value.GetRawText();
                default:
                    Problem(Join(at, name), "Give text.");
                    return null;
            }
        }

        public IReadOnlyList<string>? TextList(JsonElement obj, string name)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
            {
                Problem(name, "Give a list of keys.");
                return null;
            }

            return [.. value.EnumerateArray().Select(v => v.GetString()!)];
        }

        public int? Int(JsonElement obj, string name, int min, int max)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Number
                || !int.TryParse(value.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                || number < min || number > max)
            {
                Problem(name, $"Give a whole number of at least {min}.");
                return null;
            }

            return number;
        }

        public bool? Bool(JsonElement obj, string name, string at)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return value.GetBoolean();
            }

            Problem(Join(at, name), "Give true or false.");
            return null;
        }

        public TEnum Enum<TEnum>(JsonElement obj, string name, string at, TEnum fallback, bool required = false)
            where TEnum : struct, Enum
        {
            var text = Text(obj, name, at);
            if (text is null)
            {
                if (required)
                {
                    Problem(Join(at, name), $"'{name}' is required: {string.Join(", ", EnumStrings.Values<TEnum>())}.");
                }

                return fallback;
            }

            if (EnumStrings.TryParse<TEnum>(text, out var value))
            {
                return value;
            }

            Problem(Join(at, name), $"Use one of {string.Join(", ", EnumStrings.Values<TEnum>())}.");
            return fallback;
        }

        private static string Join(string? at, string name) => at is null ? name : $"{at}.{name}";
    }
}
