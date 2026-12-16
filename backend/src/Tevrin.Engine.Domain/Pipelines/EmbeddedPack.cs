using System.Reflection;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-433 (1.0.0), FR-579 (1.1.0): the official pack loader. A pack's files are embedded under its folder,
/// <see cref="FolderOf"/> (<c>Packs/&lt;pack id&gt;/</c>), by convention (<c>Definitions/&lt;name&gt;</c>,
/// <c>Schemas/&lt;name&gt;</c>, <c>Prompts/&lt;name&gt;.md</c> and <c>Rules/&lt;key&gt;.rule.yaml</c>), and
/// <see cref="Register"/> reads them from the pack's assembly and registers them, in a fixed order: definitions, schemas,
/// prompts, context names, job types, guards, handlers (never external), then (1.0.0) rule files and aliases. By default a
/// pack registers every file in its folder (ordinal order); a pack with compiled code names its files in its own order
/// instead. <see cref="PackFolders"/> finds the packs of an assembly by folder. It lives next to
/// <see cref="IPipelinePack"/> so the loader stays pure: reading an embedded resource needs only <see cref="Assembly"/>.
/// </summary>
public abstract class EmbeddedPack : IPipelinePack
{
    /// <summary>FR-579 (1.1.0): the folder every pack folder sits in (logical name prefix).</summary>
    public const string PacksFolder = "Packs/";

    /// <summary>The embedded definitions' folder, inside a pack's folder.</summary>
    public const string DefinitionsFolder = "Definitions/";

    /// <summary>The embedded JSON schemas' folder (logical name prefix).</summary>
    public const string SchemasFolder = "Schemas/";

    /// <summary>The embedded prompt templates' folder (logical name prefix); a prompt's file is <c>&lt;name&gt;.md</c>.</summary>
    public const string PromptsFolder = "Prompts/";

    /// <summary>A prompt template's file extension.</summary>
    public const string PromptExtension = ".md";

    /// <summary>FR-518 (1.0.0): the embedded rule files' folder (logical name prefix); a rule's file is
    /// <c>&lt;key&gt;.rule.yaml</c>.</summary>
    public const string RulesFolder = "Rules/";

    /// <summary>A rule file's extension.</summary>
    public const string RuleExtension = ".rule.yaml";

    public abstract string Id { get; }

    /// <summary>FR-579: the assembly the pack's folder is embedded in (by default the pack class's own).</summary>
    protected virtual Assembly ResourceAssembly => GetType().Assembly;

    /// <summary>The definitions' file names (and source names), in registration order: by default every file in the
    /// folder's <see cref="DefinitionsFolder"/>.</summary>
    protected virtual IEnumerable<string> Definitions => FilesIn(DefinitionsFolder, string.Empty);

    /// <summary>The JSON schemas' file names, in registration order: by default every file in <see cref="SchemasFolder"/>.</summary>
    protected virtual IEnumerable<string> Schemas => FilesIn(SchemasFolder, string.Empty);

    /// <summary>The prompt templates' names (the file without <see cref="PromptExtension"/>), in registration order: by
    /// default every <c>.md</c> file in <see cref="PromptsFolder"/>.</summary>
    protected virtual IEnumerable<string> Prompts => FilesIn(PromptsFolder, PromptExtension);

    /// <summary>The context section names the pack's providers supply.</summary>
    protected virtual IEnumerable<string> ContextNames => [];

    /// <summary>The job types the pack handles.</summary>
    protected virtual IEnumerable<string> JobTypes => [];

    /// <summary>The guard names (<c>&lt;pack&gt;.&lt;name&gt;</c>).</summary>
    protected virtual IEnumerable<string> Guards => [];

    /// <summary>The stage handler names (<c>&lt;pack&gt;.&lt;name&gt;</c>), none external.</summary>
    protected virtual IEnumerable<string> Handlers => [];

    /// <summary>FR-518 (1.0.0): the rule keys whose files (<c>Rules/&lt;key&gt;.rule.yaml</c>) the pack embeds: by default
    /// every rule file in <see cref="RulesFolder"/>.</summary>
    protected virtual IEnumerable<string> Rules => FilesIn(RulesFolder, RuleExtension);

    /// <summary>FR-519 (1.0.0): the aliases from an earlier version's guard or handler name to the rule that replaced it.</summary>
    protected virtual IEnumerable<KeyValuePair<string, string>> Aliases => [];

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var assembly = ResourceAssembly;
        var folder = FolderOf(Id);
        foreach (var name in Definitions)
        {
            using var yaml = OpenResource(assembly, folder + DefinitionsFolder + name);
            registry.AddDefinition(name, yaml);
        }

        foreach (var schema in Schemas)
        {
            registry.AddSchema(schema, ReadResource(assembly, folder + SchemasFolder + schema));
        }

        foreach (var prompt in Prompts)
        {
            registry.AddPrompt(prompt, ReadResource(assembly, folder + PromptsFolder + prompt + PromptExtension));
        }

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

        foreach (var rule in Rules)
        {
            registry.AddRule(rule + RuleExtension, ReadResource(assembly, folder + RulesFolder + rule + RuleExtension));
        }

        foreach (var (name, rule) in Aliases)
        {
            registry.AddAlias(name, rule);
        }
    }

    /// <summary>FR-579: the folder (logical name prefix) of pack <paramref name="packId"/>'s files: <c>Packs/&lt;pack id&gt;/</c>.</summary>
    public static string FolderOf(string packId)
    {
        ArgumentException.ThrowIfNullOrEmpty(packId);
        return PacksFolder + packId + "/";
    }

    /// <summary>The embedded resource <paramref name="resource"/> (a logical name such as
    /// <c>Packs/coach/Definitions/x.pipeline.yaml</c>) of <paramref name="assembly"/>; throws when it isn't embedded.</summary>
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
    /// (e.g. <c>Definitions/x.pipeline.yaml</c>).</summary>
    protected static Stream OpenPackResource(Assembly assembly, string packId, string resource) =>
        OpenResource(assembly, FolderOf(packId) + resource);

    /// <summary>FR-579: the text (UTF-8) of pack <paramref name="packId"/>'s resource <paramref name="resource"/>, a name
    /// inside its folder.</summary>
    protected static string ReadPackResource(Assembly assembly, string packId, string resource) =>
        ReadResource(assembly, FolderOf(packId) + resource);

    /// <summary>The files directly in <paramref name="kindFolder"/> of this pack's folder that end with
    /// <paramref name="extension"/>, without it, in ordinal order.</summary>
    private IEnumerable<string> FilesIn(string kindFolder, string extension)
    {
        var prefix = FolderOf(Id) + kindFolder;
        return ResourceAssembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(extension, StringComparison.Ordinal)
                && n.IndexOf('/', prefix.Length) < 0)
            .Select(n => n[prefix.Length..^extension.Length])
            .Where(n => n.Length > 0)
            .Order(StringComparer.Ordinal);
    }
}
