using System.Reflection;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-433 (1.0.0), FR-579, FR-623 (1.1.0): the official pack loader. A pack's files are embedded under its folder,
/// <see cref="FolderOf"/> (<c>Packs/&lt;pack id&gt;/</c>), in the 1.0.0 import format: <see cref="ManifestFile"/>,
/// <c>agents/&lt;key&gt;.md</c>, <c>artifacts/&lt;key&gt;.schema.json</c>, <c>rules/&lt;key&gt;.rule.yaml</c> and
/// <c>pipelines/&lt;key&gt;.pipeline.yaml</c>. <see cref="Register"/> hands every one of them to
/// <see cref="IPackRegistry.AddPackFiles"/>, which reads them with the user-pack import reader (one reader for official
/// and user packs), then registers in code what a pack file can't grant: context names, job types, guards, handlers
/// (never external) and aliases. <see cref="PackFolders"/> finds the packs of an assembly by folder. It lives next to
/// <see cref="IPipelinePack"/> so the loader stays pure: reading an embedded resource needs only <see cref="Assembly"/>.
/// </summary>
public abstract class EmbeddedPack : IPipelinePack
{
    /// <summary>FR-579 (1.1.0): the folder every pack folder sits in (logical name prefix).</summary>
    public const string PacksFolder = "Packs/";

    /// <summary>FR-623: the pack's manifest, at the root of its folder.</summary>
    public const string ManifestFile = "tevrin-pack.yaml";

    /// <summary>FR-623: the pipelines' folder, inside a pack's folder; a pipeline's file is <c>&lt;key&gt;.pipeline.yaml</c>.</summary>
    public const string PipelinesFolder = "pipelines/";

    /// <summary>FR-623: the JSON schemas' folder; a schema's file is <c>&lt;artifact key&gt;.schema.json</c>.</summary>
    public const string ArtifactsFolder = "artifacts/";

    /// <summary>FR-623: the agents' folder; an agent's file is <c>&lt;key&gt;.md</c>, its prompt template
    /// <c>&lt;pack&gt;.&lt;key&gt;</c>.</summary>
    public const string AgentsFolder = "agents/";

    /// <summary>An agent file's extension.</summary>
    public const string AgentExtension = ".md";

    /// <summary>FR-518 (1.0.0), FR-623: the rule files' folder; a rule's file is <c>&lt;key&gt;.rule.yaml</c>.</summary>
    public const string RulesFolder = "rules/";

    /// <summary>A rule file's extension.</summary>
    public const string RuleExtension = ".rule.yaml";

    /// <summary>A pipeline file's extension.</summary>
    public const string PipelineExtension = ".pipeline.yaml";

    /// <summary>A schema file's extension.</summary>
    public const string SchemaExtension = ".schema.json";

    public abstract string Id { get; }

    /// <summary>FR-579: the assembly the pack's folder is embedded in (by default the pack class's own).</summary>
    protected virtual Assembly ResourceAssembly => GetType().Assembly;

    /// <summary>The pipelines' file names (<c>&lt;key&gt;.pipeline.yaml</c>, the definitions' source names), in
    /// registration order: by default every file in <see cref="PipelinesFolder"/>, in ordinal order. A pack names them
    /// only to keep another order.</summary>
    protected virtual IEnumerable<string> Definitions => FilesIn(PipelinesFolder);

    /// <summary>The context section names the pack's providers supply.</summary>
    protected virtual IEnumerable<string> ContextNames => [];

    /// <summary>The job types the pack handles.</summary>
    protected virtual IEnumerable<string> JobTypes => [];

    /// <summary>The guard names (<c>&lt;pack&gt;.&lt;name&gt;</c>).</summary>
    protected virtual IEnumerable<string> Guards => [];

    /// <summary>The stage handler names (<c>&lt;pack&gt;.&lt;name&gt;</c>), none external.</summary>
    protected virtual IEnumerable<string> Handlers => [];

    /// <summary>FR-519 (1.0.0): the aliases from an earlier version's guard or handler name to the rule that replaced it.</summary>
    protected virtual IEnumerable<KeyValuePair<string, string>> Aliases => [];

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddPackFiles(PackFiles());
        foreach (var context in ContextNames)
        {
            registry.AddContextName(context);
        }

        foreach (var jobType in JobTypes)
        {
            registry.AddJobType(jobType);
        }

        foreach (var guard in Guards)
        {
            registry.AddGuard(guard);
        }

        foreach (var handler in Handlers)
        {
            registry.AddStageHandler(handler, external: false);
        }

        foreach (var (name, rule) in Aliases)
        {
            registry.AddAlias(name, rule);
        }
    }

    /// <summary>
    /// FR-623: every file of the pack's folder, by its path in the folder: the manifest, the pipelines in
    /// <see cref="Definitions"/> order, then every other file in ordinal order. A pipeline file not named in
    /// <see cref="Definitions"/> is a programming error, as is a named one that isn't embedded.
    /// </summary>
    public IReadOnlyList<PackFileText> PackFiles()
    {
        var assembly = ResourceAssembly;
        var folder = FolderOf(Id);
        var paths = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(folder, StringComparison.Ordinal))
            .Select(n => n[folder.Length..])
            .ToList();
        var pipelines = Definitions.Select(d => PipelinesFolder + d).ToList();
        if (paths.FirstOrDefault(p => p.StartsWith(PipelinesFolder, StringComparison.Ordinal) && !pipelines.Contains(p, StringComparer.Ordinal)) is { } unnamed)
        {
            throw new InvalidOperationException($"Pack '{Id}' doesn't name its pipeline file '{unnamed}' in its definitions.");
        }

        var ordered = paths.Where(p => p == ManifestFile)
            .Concat(pipelines)
            .Concat(paths.Where(p => p != ManifestFile && !p.StartsWith(PipelinesFolder, StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        return [.. ordered.Select(p => new PackFileText(p, ReadResource(assembly, folder + p)))];
    }

    /// <summary>FR-579: the folder (logical name prefix) of pack <paramref name="packId"/>'s files: <c>Packs/&lt;pack id&gt;/</c>.</summary>
    public static string FolderOf(string packId)
    {
        ArgumentException.ThrowIfNullOrEmpty(packId);
        return PacksFolder + packId + "/";
    }

    /// <summary>The embedded resource <paramref name="resource"/> (a logical name such as
    /// <c>Packs/coach/pipelines/x.pipeline.yaml</c>) of <paramref name="assembly"/>; throws when it isn't embedded.</summary>
    protected static Stream OpenResource(Assembly assembly, string resource)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"'{resource}' is not embedded in {assembly.GetName().Name}.");
    }

    /// <summary>An embedded resource's text (UTF-8).</summary>
    protected static string ReadResource(Assembly assembly, string resource)
    {
        using var stream = OpenResource(assembly, resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>FR-579: pack <paramref name="packId"/>'s resource <paramref name="resource"/>, a name inside its folder
    /// (e.g. <c>pipelines/x.pipeline.yaml</c>).</summary>
    protected static Stream OpenPackResource(Assembly assembly, string packId, string resource) =>
        OpenResource(assembly, FolderOf(packId) + resource);

    /// <summary>FR-579: the text (UTF-8) of pack <paramref name="packId"/>'s resource <paramref name="resource"/>, a name
    /// inside its folder.</summary>
    protected static string ReadPackResource(Assembly assembly, string packId, string resource) =>
        ReadResource(assembly, FolderOf(packId) + resource);

    /// <summary>The file names directly in <paramref name="kindFolder"/> of this pack's folder, in ordinal order.</summary>
    private IEnumerable<string> FilesIn(string kindFolder)
    {
        var prefix = FolderOf(Id) + kindFolder;
        return ResourceAssembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.IndexOf('/', prefix.Length) < 0)
            .Select(n => n[prefix.Length..])
            .Where(n => n.Length > 0)
            .Order(StringComparer.Ordinal);
    }
}
