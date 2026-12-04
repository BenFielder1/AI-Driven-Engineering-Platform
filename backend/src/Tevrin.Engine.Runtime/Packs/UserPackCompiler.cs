using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>A problem with one pipeline of a user pack: the pipeline's key, then the definition error (§4.49, §4.105).</summary>
public sealed record UserPackDiagnostic(string Pipeline, string Code, string Path, string Message)
{
    public override string ToString() => $"{Code} at {Pipeline}:{Path}: {Message}";
}

/// <summary>
/// The outcome of compiling a user pack: every pipeline's diagnostics and, when there are none, the definitions by
/// pipeline key and the pack's snapshot (§4.104).
/// </summary>
public sealed record UserPackCompilation(
    IReadOnlyList<UserPackDiagnostic> Diagnostics,
    IReadOnlyDictionary<string, PipelineDefinition> Definitions,
    PackSnapshot? Snapshot)
{
    public bool IsValid => Diagnostics.Count == 0 && Snapshot is not null;
}

/// <summary>
/// FR-460, FR-465, FR-466 (1.0.0): compiles a user pack's current content. Each <c>yaml</c> pipeline is parsed with the
/// engine's loader, its <c>agents:</c> bindings get their user-agent job types
/// (<see cref="UserPackAgents.WithBindingJobTypes"/>), and it is checked by the definition validator against the pack's
/// own catalog (<see cref="CatalogFor"/>, with the bindings' user-agent job types) and by the user-pack rules (<see cref="UserPackDefinitionRules"/>). A
/// <c>canvas</c> pipeline compiles from M92 (until then it is a <c>DEF_PARSE</c> diagnostic). With no diagnostics the
/// snapshot holds every pipeline's definition.
/// </summary>
public static class UserPackCompiler
{
    public static UserPackCompilation Compile(UserPackContent content, string? slug, OfficialPackNames official)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(official);
        var catalog = CatalogFor(content, official);
        var diagnostics = new List<UserPackDiagnostic>();
        var definitions = new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal);
        foreach (var pipeline in content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var (definition, errors) = CompileOne(content, pipeline, slug, official, catalog);
            diagnostics.AddRange(errors.Select(e => new UserPackDiagnostic(pipeline.Key, e.Code, e.Path, e.Message)));
            if (definition is not null && errors.Count == 0)
            {
                definitions[pipeline.Key] = definition;
            }
        }

        var snapshot = diagnostics.Count == 0 ? PackSnapshot.From(content, definitions) : null;
        return new UserPackCompilation(diagnostics, definitions, snapshot);
    }

    /// <summary>
    /// The catalog a user pack's definitions are validated against: the official guards, handlers and tools (so naming
    /// one is only the user-pack rule's <c>DEF_USER_PACK_*</c>), the pack's own tools with their tiers, the <c>json</c>
    /// templates' schemas (<c>&lt;key&gt;.schema.json</c>, with the invalid ones) and the
    /// agents' prompts by key.
    /// </summary>
    public static PackCatalog CatalogFor(UserPackContent content, OfficialPackNames official)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(official);
        var schemas = SchemasOf(content);
        return new PackCatalog
        {
            Guards = official.Guards,
            Handlers = official.Handlers,
            Tools = [.. content.Tools.Select(t => t.Key).Concat(official.Tools).Distinct(StringComparer.Ordinal)],
            ToolTiers = content.Tools.GroupBy(t => t.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Tier, StringComparer.Ordinal),
            Schemas = [.. schemas.Keys],
            InvalidSchemas = JsonSchemaCheck.Problems(schemas),
            Prompts = content.Agents
                .GroupBy(a => a.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => UserPackAgents.TemplateSource(g.First().Prompt, g.First().PromptVersion), StringComparer.Ordinal),
        };
    }

    /// <summary>The <c>json</c> templates' schemas by schema name (<see cref="UserPackAgents.SchemaNameOf"/>).</summary>
    public static IReadOnlyDictionary<string, string> SchemasOf(UserPackContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var schemas = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var template in content.Artifacts.Where(a => a is { Format: UserPackArtifactFormat.Json, Schema: not null }))
        {
            schemas[UserPackAgents.SchemaNameOf(template.Key)] = template.Schema!;
        }

        return schemas;
    }

    /// <summary>FR-454: why <paramref name="schema"/> isn't a valid JSON Schema (draft 2020-12, as the engine checks a
    /// pack's embedded schemas), or <c>null</c> when it is.</summary>
    public static string? SchemaProblem(string schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return JsonSchemaCheck.Problem(schema, new Dictionary<string, string>(StringComparer.Ordinal));
    }

    private static (PipelineDefinition? Definition, IReadOnlyList<DefinitionError> Errors) CompileOne(
        UserPackContent content, UserPackPipeline pipeline, string? slug, OfficialPackNames official, PackCatalog catalog)
    {
        if (pipeline.Mode != UserPackPipelineMode.Yaml)
        {
            return (null, [new DefinitionError(DefinitionErrorCodes.Parse, "$", "Canvas pipelines can't run yet; switch the pipeline to YAML.")]);
        }

        if (string.IsNullOrWhiteSpace(pipeline.Yaml))
        {
            return (null, [new DefinitionError(DefinitionErrorCodes.Parse, "$", "The pipeline has no YAML.")]);
        }

        var parsed = PipelineDefinitionLoader.Parse(pipeline.Yaml);
        if (parsed.Definition is not { } parsedDefinition)
        {
            return (null, parsed.Errors);
        }

        var models = content.Agents.GroupBy(a => a.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Model, StringComparer.Ordinal);
        var definition = UserPackAgents.WithAgentModels(UserPackAgents.WithBindingJobTypes(parsedDefinition), models);
        var withJobTypes = catalog with { JobTypes = UserPackAgents.JobTypesOf(definition) };
        var errors = DefinitionErrorCodes.Merge(parsed.Errors, PipelineDefinitionValidator.Validate(definition, withJobTypes));
        var scope = UserPackScope.For(content, pipeline.Key, slug, official);
        return (definition, [.. errors, .. UserPackDefinitionRules.Validate(definition, scope)]);
    }
}
