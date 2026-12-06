using System.Reflection;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-433 (1.0.0): the official pack loader. A pack that embeds its files by convention (<c>Definitions/&lt;name&gt;</c>,
/// <c>Schemas/&lt;name&gt;</c> and <c>Prompts/&lt;name&gt;.md</c>, as the packs' project files declare them) names what it
/// provides, and <see cref="Register"/> reads the files from the pack's assembly and registers them, in a fixed order:
/// definitions, schemas, prompts, context names, job types, guards, handlers (never external), then (1.0.0) rule files
/// (<c>Rules/&lt;key&gt;.rule.yaml</c>) and aliases. It lives next to
/// <see cref="IPipelinePack"/> because a pack references only the engine domain (D-0.7.0-23); reading an embedded resource
/// needs only <see cref="Assembly"/>, so the engine domain stays pure.
/// </summary>
public abstract class EmbeddedPack : IPipelinePack
{
    /// <summary>The embedded definitions' folder (logical name prefix).</summary>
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

    /// <summary>The definitions' file names (and source names), in registration order.</summary>
    protected abstract IEnumerable<string> Definitions { get; }

    /// <summary>The JSON schemas' file names, in registration order.</summary>
    protected abstract IEnumerable<string> Schemas { get; }

    /// <summary>The prompt templates' names (the file without <see cref="PromptExtension"/>), in registration order.</summary>
    protected abstract IEnumerable<string> Prompts { get; }

    /// <summary>The context section names the pack's providers supply.</summary>
    protected virtual IEnumerable<string> ContextNames => [];

    /// <summary>The job types the pack handles.</summary>
    protected virtual IEnumerable<string> JobTypes => [];

    /// <summary>The guard names (<c>&lt;pack&gt;.&lt;name&gt;</c>).</summary>
    protected virtual IEnumerable<string> Guards => [];

    /// <summary>The stage handler names (<c>&lt;pack&gt;.&lt;name&gt;</c>), none external.</summary>
    protected virtual IEnumerable<string> Handlers => [];

    /// <summary>FR-518 (1.0.0): the rule keys whose files (<c>Rules/&lt;key&gt;.rule.yaml</c>) the pack embeds.</summary>
    protected virtual IEnumerable<string> Rules => [];

    /// <summary>FR-519 (1.0.0): the aliases from an earlier version's guard or handler name to the rule that replaced it.</summary>
    protected virtual IEnumerable<KeyValuePair<string, string>> Aliases => [];

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var assembly = GetType().Assembly;
        foreach (var name in Definitions)
        {
            using var yaml = OpenResource(assembly, DefinitionsFolder + name);
            registry.AddDefinition(name, yaml);
        }

        foreach (var schema in Schemas)
        {
            registry.AddSchema(schema, ReadResource(assembly, SchemasFolder + schema));
        }

        foreach (var prompt in Prompts)
        {
            registry.AddPrompt(prompt, ReadResource(assembly, PromptsFolder + prompt + PromptExtension));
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
            registry.AddRule(rule + RuleExtension, ReadResource(assembly, RulesFolder + rule + RuleExtension));
        }

        foreach (var (name, rule) in Aliases)
        {
            registry.AddAlias(name, rule);
        }
    }

    /// <summary>The embedded resource <paramref name="resource"/> (a logical name such as <c>Definitions/x.pipeline.yaml</c>)
    /// of <paramref name="assembly"/>; throws when it isn't embedded.</summary>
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
}
