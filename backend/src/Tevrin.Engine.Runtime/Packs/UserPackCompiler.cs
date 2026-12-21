using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>A problem with one pipeline of a user pack: the pipeline's key, then the definition error (§4.49, §4.105). For a
/// <c>canvas</c> pipeline (FR-460) it names the node or edge it is about when known.</summary>
public sealed record UserPackDiagnostic(string Pipeline, string Code, string Path, string Message)
{
    public string? NodeId { get; init; }

    public string? EdgeId { get; init; }

    public override string ToString() => $"{Code} at {Pipeline}:{Path}: {Message}";
}

/// <summary>
/// The outcome of compiling a user pack: every pipeline's diagnostics, the definitions of the pipelines that compile with
/// none (by key), and the snapshot of the pack with only those pipelines (§4.104; components stay whole), or <c>null</c>
/// when no pipeline compiles. FR-466 (M92 decision): a valid pipeline runs while another has errors (<see cref="CanRun"/>);
/// publishing needs every pipeline valid (<see cref="IsValid"/>). FR-514 (M94): <see cref="RuleDiagnostics"/> are the
/// rules' problems (a failing example is <c>RULE_EXAMPLE_FAILED</c>); any of them stops the pack running and publishing.
/// </summary>
public sealed record UserPackCompilation(
    IReadOnlyList<UserPackDiagnostic> Diagnostics,
    IReadOnlyDictionary<string, PipelineDefinition> Definitions,
    PackSnapshot? Snapshot)
{
    /// <summary>FR-514: every rule's problems, rules in key order (<see cref="UserPackRules.DiagnosticsOf(UserPackContent, CancellationToken)"/>).</summary>
    public IReadOnlyList<UserPackRuleDiagnostic> RuleDiagnostics { get; init; } = [];

    /// <summary>Every pipeline compiles with no diagnostics and every rule agrees with its examples (what a publish needs).</summary>
    public bool IsValid => Diagnostics.Count == 0 && RuleDiagnostics.Count == 0 && Snapshot is not null;

    /// <summary>At least one pipeline compiles and no rule has a problem (FR-514), so the draft can run it.</summary>
    public bool CanRun => Snapshot is not null && RuleDiagnostics.Count == 0;

    /// <summary>
    /// FR-467: the pack can be published: every pipeline compiles and no secret its tools use is missing.
    /// </summary>
    /// <remarks>
    /// Publishing (PR 6) must check this, never <see cref="CanRun"/> or the presence of a <see cref="Snapshot"/>: a draft
    /// snapshot leaves out the pipelines that don't compile, and a published version must hold every pipeline.
    /// </remarks>
    public bool CanPublish(int missingSecrets) => IsValid && missingSecrets == 0;

    /// <summary>The diagnostics of pipeline <paramref name="key"/>.</summary>
    public IReadOnlyList<UserPackDiagnostic> DiagnosticsOf(string key) => [.. Diagnostics.Where(d => d.Pipeline == key)];
}

/// <summary>
/// FR-460, FR-465, FR-466 (1.0.0): compiles a user pack's current content. Each <c>yaml</c> pipeline is parsed with the
/// engine's loader, its <c>agents:</c> bindings get their user-agent job types
/// (<see cref="UserPackAgents.WithBindingJobTypes"/>), and it is checked by the definition validator against the pack's
/// own catalog (<see cref="CatalogFor"/>, with the bindings' user-agent job types) and by the user-pack rules (<see cref="UserPackDefinitionRules"/>). A
/// <c>canvas</c> pipeline (M92) is compiled by <see cref="CanvasCompiler"/> and then checked the same way, each definition
/// problem naming the node its stage came from. The snapshot holds the definitions of the pipelines with no diagnostics
/// (FR-466: an invalid pipeline is left out, as an export leaves out a canvas that doesn't compile).
/// </summary>
public static class UserPackCompiler
{
    public static UserPackCompilation Compile(
        UserPackContent content, string? slug, OfficialPackNames official, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(official);
        var catalog = CatalogFor(content, official);
        var diagnostics = new List<UserPackDiagnostic>();
        var definitions = new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal);
        foreach (var pipeline in content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var (definition, errors) = CompileOne(content, pipeline, slug, official, catalog);
            diagnostics.AddRange(errors);
            if (definition is not null && errors.Count == 0)
            {
                definitions[pipeline.Key] = definition;
            }
        }

        var kept = KeptDataSourcesOf(content, official);
        var snapshot = definitions.Count == 0
            ? null
            : PackSnapshot.From(
                content with { Pipelines = [.. content.Pipelines.Where(p => definitions.ContainsKey(p.Key))] },
                definitions,
                official.CopyOf is { } origin && kept.Count > 0 ? new OfficialDataSources(origin, kept) : null);
        return new UserPackCompilation(diagnostics, definitions, snapshot) { RuleDiagnostics = UserPackRules.DiagnosticsOf(content, official, cancellationToken) };
    }

    /// <summary>FR-624: the keys of the pack's rules that are its official origin's data sources, unchanged.</summary>
    public static IReadOnlyCollection<string> KeptDataSourcesOf(UserPackContent content, OfficialPackNames official)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(official);
        return official.KeptDataSources.Count == 0
            ? []
            : [.. content.Rules.Where(r => official.KeepsDataSource(r.Key, r.Type, r.Definition)).Select(r => r.Key)];
    }

    /// <summary>
    /// The catalog a user pack's definitions are validated against: the official guards, handlers and tools (so naming
    /// one is only the user-pack rule's <c>DEF_USER_PACK_*</c>), the pack's own tools with their tiers, the <c>json</c>
    /// templates' schemas (<c>&lt;key&gt;.schema.json</c>, with the invalid ones), the
    /// agents' prompts by key and (FR-513) the pack's rules.
    /// </summary>
    public static PackCatalog CatalogFor(UserPackContent content, OfficialPackNames official)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(official);
        var schemas = SchemasOf(content);
        var rules = Rules.PackRuleSet.From(content.Rules, KeptDataSourcesOf(content, official));
        return new PackCatalog
        {
            // FR-513, §4.105: a user pack names only its own rules.
            Rules = rules.Rules,
            InvalidRules = rules.Invalid,
            UnknownRuleCode = DefinitionErrorCodes.UserPackReference,
            Guards = official.Guards,
            Handlers = official.Handlers,
            ContextNames = official.KeptContexts, // FR-624: only a copy of an official pack has any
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

    /// <summary>
    /// FR-460: compiles one pipeline of <paramref name="content"/> (which may be a draft the editor hasn't saved) and returns
    /// its definition, when it compiles, and every diagnostic.
    /// </summary>
    public static (PipelineDefinition? Definition, IReadOnlyList<UserPackDiagnostic> Diagnostics) CompilePipeline(
        UserPackContent content, UserPackPipeline pipeline, string? slug, OfficialPackNames official)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(official);
        return CompileOne(content, pipeline, slug, official, CatalogFor(content, official));
    }

    /// <summary>
    /// FR-459: a <c>yaml</c> pipeline parsed and given the user pack's job types and agent models, as a run would see it
    /// (no validation), or <c>null</c> when the YAML doesn't parse.
    /// </summary>
    public static PipelineDefinition? ParseYaml(UserPackContent content, string yaml)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(yaml);
        return PipelineDefinitionLoader.Parse(yaml) is { Definition: { } parsed, Errors.Count: 0 } ? Prepared(content, parsed) : null;
    }

    private static PipelineDefinition Prepared(UserPackContent content, PipelineDefinition parsed)
    {
        var models = content.Agents.GroupBy(a => a.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Model, StringComparer.Ordinal);
        return UserPackAgents.WithAgentChoices(UserPackAgents.WithAgentModels(UserPackAgents.WithBindingJobTypes(parsed), models), content.Agents);
    }

    private static (PipelineDefinition? Definition, IReadOnlyList<UserPackDiagnostic> Diagnostics) CompileOne(
        UserPackContent content, UserPackPipeline pipeline, string? slug, OfficialPackNames official, PackCatalog catalog)
    {
        UserPackDiagnostic Of(DefinitionError e, string? nodeId = null) => new(pipeline.Key, e.Code, e.Path, e.Message) { NodeId = nodeId };
        var scope = UserPackScope.For(content, pipeline.Key, slug, official);
        if (pipeline.Mode == UserPackPipelineMode.Canvas)
        {
            if (PackLimits.CheckCanvas(pipeline.Canvas) is { } tooLarge)
            {
                return (null, [new UserPackDiagnostic(pipeline.Key, DefinitionErrorCodes.UserPackLimit, "$", tooLarge.Message)]);
            }

            var canvas = CanvasCompiler.Compile(pipeline.Canvas, content, scope.PipelineId, pipeline.Title);
            if (canvas.Definition is not { } canvasDefinition)
            {
                return (null, [.. canvas.Diagnostics.Select(d => new UserPackDiagnostic(pipeline.Key, d.Code, d.Path, d.Message) { NodeId = d.NodeId, EdgeId = d.EdgeId })]);
            }

            // FR-609: validator, veto and branch agents follow their own agent's provider choice.
            var compiled = UserPackAgents.WithAgentChoices(canvasDefinition, content.Agents);
            var canvasErrors = Check(compiled, catalog, scope, []);
            return (compiled, [.. canvasErrors.Select(e => Of(e, canvas.NodeOf(e.Path)))]);
        }

        if (string.IsNullOrWhiteSpace(pipeline.Yaml))
        {
            return (null, [Of(new DefinitionError(DefinitionErrorCodes.Parse, "$", "The pipeline has no YAML."))]);
        }

        if (PackLimits.CheckYaml(pipeline.Yaml) is { } yamlTooLarge)
        {
            return (null, [new UserPackDiagnostic(pipeline.Key, DefinitionErrorCodes.UserPackLimit, "$", yamlTooLarge.Message)]);
        }

        var parsed = PipelineDefinitionLoader.Parse(pipeline.Yaml);
        if (parsed.Definition is not { } parsedDefinition)
        {
            return (null, [.. parsed.Errors.Select(e => Of(e))]);
        }

        var definition = Prepared(content, parsedDefinition);
        return (definition, [.. Check(definition, catalog, scope, parsed.Errors).Select(e => Of(e))]);
    }

    /// <summary>The definition validator (with the bindings' user-agent job types) and the user-pack rules.</summary>
    private static IReadOnlyList<DefinitionError> Check(PipelineDefinition definition, PackCatalog catalog, UserPackScope scope, IReadOnlyList<DefinitionError> parseErrors)
    {
        var withJobTypes = catalog with { JobTypes = UserPackAgents.JobTypesOf(definition) };
        var errors = DefinitionErrorCodes.Merge(parseErrors, PipelineDefinitionValidator.Validate(definition, withJobTypes));
        return [.. errors, .. UserPackDefinitionRules.Validate(definition, scope)];
    }
}
