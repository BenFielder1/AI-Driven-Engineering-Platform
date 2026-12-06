using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;

namespace Tevrin.Engine.Runtime.Pipelines;

/// <summary>
/// One registered definition after loading: its pack and source name, the model, hash and canonical JSON (when it
/// parsed) and every error. <see cref="IsValid"/> when there are none.
/// </summary>
public sealed record LoadedPipelineDefinition(
    string PackId,
    string Name,
    PipelineDefinition? Definition,
    string? Hash,
    string? CanonicalJson,
    IReadOnlyList<DefinitionError> Errors)
{
    public bool IsValid => Definition is not null && Errors.Count == 0;

    /// <summary>FR-330: who controls the pipeline's runs, as its pack declares (<see cref="IPipelinePack.RunControlOf"/>).</summary>
    public RunControl RunControl { get; init; } = RunControl.Engine;
}

/// <summary>
/// FR-275–FR-278: every registered pack's definitions, loaded, hashed (§4.50) and validated (§4.49) once at startup
/// (singleton). Built from DI: all <see cref="IPipelinePack"/>s plus the host's name bindings
/// (<see cref="PipelineComponentRegistration"/>) and job handlers (<see cref="JobHandlerRegistration"/>). A name counts as
/// registered when a pack declares it or DI binds it. <see cref="TryGet"/> and <see cref="GetByHash"/> return only valid
/// definitions; <see cref="Errors"/> (and <see cref="PipelineDefinitionsHealthCheck"/>) report the rest.
/// </summary>
public sealed class PipelineRegistry
{
    private static readonly IReadOnlyDictionary<string, string> NoAliases = new Dictionary<string, string>(StringComparer.Ordinal);

    private readonly Dictionary<string, LoadedPipelineDefinition> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LoadedPipelineDefinition> _byHash = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Rules.PackRuleSet> _rules;

    public PipelineRegistry(
        IEnumerable<IPipelinePack> packs,
        IEnumerable<PipelineComponentRegistration> components,
        IEnumerable<JobHandlerRegistration> jobHandlers)
    {
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(jobHandlers);

        var registrations = new List<PackRegistration>();
        var packById = new Dictionary<string, IPipelinePack>(StringComparer.Ordinal);
        foreach (var pack in packs)
        {
            if (registrations.Any(r => r.PackId == pack.Id))
            {
                throw new InvalidOperationException($"Pipeline pack '{pack.Id}' is registered twice.");
            }

            var registration = new PackRegistration(pack.Id);
            pack.Register(registration);
            registrations.Add(registration);
            packById[pack.Id] = pack;
        }

        Packs = registrations;
        var componentList = components.ToList();
        foreach (var duplicate in componentList.GroupBy(c => (c.Kind, c.Name)).Where(g => g.Select(c => c.ImplementationType).Distinct().Count() > 1))
        {
            throw new InvalidOperationException($"Pipeline {duplicate.Key.Kind} '{duplicate.Key.Name}' is bound to more than one implementation.");
        }

        Components = componentList;
        var jobTypes = jobHandlers.Select(j => j.JobType).ToList();
        _rules = registrations.ToDictionary(r => r.PackId, r => Rules.PackRuleSet.Load(r.Rules), StringComparer.Ordinal);
        Definitions = [.. registrations.SelectMany(r => r.Definitions.Select(d => Load(d, CatalogFor(r, registrations, componentList, jobTypes) with
        {
            Rules = _rules[r.PackId].Rules,
            InvalidRules = _rules[r.PackId].Invalid,
        })))];
        Definitions = RejectDuplicateIds(Definitions);
        Definitions = RejectScopeMismatches(Definitions, registrations);

        // FR-513: a rule file that doesn't load (a parse problem, a failing example, a duplicate key) fails the pack's
        // registration as an invalid definition does.
        Definitions = [.. Definitions, .. registrations.SelectMany(r => _rules[r.PackId].FileErrors
            .GroupBy(e => e.File, StringComparer.Ordinal)
            .Select(g => new LoadedPipelineDefinition(r.PackId, g.Key, null, null, null, [.. g.Select(e => e.Error)])))];

        // FR-519: an alias names a rule the pack registers, and its old name is no longer a compiled guard or handler.
        Definitions = [.. Definitions, .. registrations
            .Select(r => (r.PackId, Errors: AliasErrors(r, _rules[r.PackId], componentList)))
            .Where(r => r.Errors.Count > 0)
            .Select(r => new LoadedPipelineDefinition(r.PackId, AliasesSource, null, null, null, r.Errors))];

        // FR-330: each parsed definition carries its pack's run-control mode.
        Definitions = [.. Definitions.Select(d => d.Definition is null
            ? d
            : d with { RunControl = packById[d.PackId].RunControlOf(d.Definition.Pipeline) })];

        foreach (var loaded in Definitions.Where(d => d.IsValid))
        {
            _byId[loaded.Definition!.Pipeline] = loaded;
            _byHash[loaded.Hash!] = loaded;
        }
    }

    /// <summary>The source name the registry reports a pack's alias errors under (FR-519).</summary>
    public const string AliasesSource = "aliases";

    /// <summary>FR-519: why <paramref name="registration"/>'s aliases are wrong: one naming no rule the pack loaded, or an
    /// old name the pack (or the host) still registers as a compiled guard or handler.</summary>
    private static List<DefinitionError> AliasErrors(
        PackRegistration registration, Rules.PackRuleSet rules, IReadOnlyList<PipelineComponentRegistration> components)
    {
        var errors = new List<DefinitionError>();
        foreach (var (name, rule) in registration.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            if (!rules.Rules.ContainsKey(rule))
            {
                errors.Add(new DefinitionError(DefinitionErrorCodes.Parse, $"aliases.{name}", $"'{name}' aliases rule '{rule}', which the pack doesn't register."));
            }

            if (registration.Guards.Contains(name) || registration.Handlers.Contains(name)
                || components.Any(c => c.Kind is PipelineComponentKind.Guard or PipelineComponentKind.StageHandler && string.Equals(c.Name, name, StringComparison.Ordinal)))
            {
                errors.Add(new DefinitionError(DefinitionErrorCodes.DuplicateId, $"aliases.{name}", $"'{name}' is an alias and still a compiled guard or handler."));
            }
        }

        return errors;
    }

    /// <summary>What each pack registered.</summary>
    public IReadOnlyList<PackRegistration> Packs { get; }

    /// <summary>The host's DI name bindings.</summary>
    public IReadOnlyList<PipelineComponentRegistration> Components { get; }

    /// <summary>Every registered definition, valid or not, in registration order.</summary>
    public IReadOnlyList<LoadedPipelineDefinition> Definitions { get; }

    /// <summary>Every definition error, across definitions.</summary>
    public IReadOnlyList<(LoadedPipelineDefinition Source, DefinitionError Error)> Errors =>
        [.. Definitions.SelectMany(d => d.Errors.Select(e => (d, e)))];

    public bool IsValid => Definitions.All(d => d.IsValid);

    /// <summary>FR-513: pack <paramref name="packId"/>'s rules (empty for a pack that isn't registered).</summary>
    public Rules.PackRuleSet RulesOf(string packId) => _rules.GetValueOrDefault(packId) ?? Rules.PackRuleSet.Empty;

    /// <summary>FR-519: pack <paramref name="packId"/>'s aliases, from an earlier version's guard or handler name to the rule
    /// that replaced it (empty for a pack that isn't registered or declares none).</summary>
    public IReadOnlyDictionary<string, string> AliasesOf(string packId) =>
        Packs.FirstOrDefault(p => string.Equals(p.PackId, packId, StringComparison.Ordinal))?.Aliases ?? NoAliases;

    /// <summary>FR-519: <paramref name="definition"/> of pack <paramref name="packId"/> with the pack's aliased names rewritten
    /// as the rules that replaced them (<see cref="RuleAliases.Apply"/>); unchanged without a pack or aliases.</summary>
    public PipelineDefinition WithAliases(PipelineDefinition definition, string? packId) =>
        packId is null ? definition : RuleAliases.Apply(definition, AliasesOf(packId), RulesOf(packId).Rules);


    /// <summary>The valid definition with id <paramref name="pipelineId"/>.</summary>
    public bool TryGet(string pipelineId, out LoadedPipelineDefinition definition) =>
        _byId.TryGetValue(pipelineId, out definition!);

    /// <summary>FR-330: who controls runs of <paramref name="pipelineId"/>; <c>null</c> when no valid definition has that id.</summary>
    public RunControl? RunControlOf(string pipelineId) =>
        _byId.TryGetValue(pipelineId, out var loaded) ? loaded.RunControl : null;

    /// <summary>The valid definition whose hash is <paramref name="hash"/>, or <c>null</c> (M58 falls back to the stored
    /// canonical content for older hashes).</summary>
    public LoadedPipelineDefinition? GetByHash(string hash) => _byHash.GetValueOrDefault(hash);

    /// <summary>FR-301: whether a pack declares <paramref name="name"/> or DI binds it (as when validating).</summary>
    public bool Registers(PipelineComponentKind kind, string name) =>
        ImplementationOf(kind, name) is not null
        || Packs.Any(p => (kind switch
        {
            PipelineComponentKind.Guard => p.Guards,
            PipelineComponentKind.StageHandler => p.Handlers,
            _ => p.Tools,
        }).Contains(name));

    /// <summary>
    /// FR-358: the tier the packs registered <paramref name="tool"/> with; <see cref="ToolTierRules.DefaultRegisteredTier"/>
    /// for a tool registered without one or bound only in DI; <c>null</c> when nothing registers it. For the runner's
    /// call-time check, which also covers runs pinned before a pack re-tiered a tool.
    /// </summary>
    public ToolTier? ToolTierOf(string tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (!Registers(PipelineComponentKind.Tool, tool))
        {
            return null;
        }

        return Packs.Select(p => p.ToolTiers.TryGetValue(tool, out var tier) ? tier : (ToolTier?)null).Max()
            ?? ToolTierRules.DefaultRegisteredTier;
    }

    /// <summary>
    /// FR-358, D-0.8.0-28: the tools bound in DI (<c>AddPipelineTool</c>) that no pack registers with <c>AddTool</c>, so
    /// they have no registered tier and count as <see cref="ToolTierRules.DefaultRegisteredTier"/> (<c>write</c>), running
    /// without approval. Distinct, in binding order; the startup logs a warning for each.
    /// </summary>
    public IReadOnlyList<string> UnclassifiedTools =>
        [.. Components
            .Where(c => c.Kind == PipelineComponentKind.Tool && !Packs.Any(p => p.ToolTiers.ContainsKey(c.Name)))
            .Select(c => c.Name)
            .Distinct(StringComparer.Ordinal)];

    /// <summary>FR-360: whether a pack registered handler or tool <paramref name="name"/> with <c>external: true</c>.</summary>
    public bool IsExternal(PipelineComponentKind kind, string name) =>
        kind switch
        {
            PipelineComponentKind.StageHandler => Packs.Any(p => p.ExternalHandlers.Contains(name)),
            PipelineComponentKind.Tool => Packs.Any(p => p.ExternalTools.Contains(name)),
            _ => false,
        };

    /// <summary>The DI implementation type bound to <paramref name="name"/>, or <c>null</c>.</summary>
    public Type? ImplementationOf(PipelineComponentKind kind, string name) =>
        Components.FirstOrDefault(c => c.Kind == kind && c.Name == name)?.ImplementationType;

    /// <summary>The catalog a pack's definitions are validated against: global names, the pack's own schemas and settings.</summary>
    private static PackCatalog CatalogFor(
        PackRegistration pack,
        List<PackRegistration> all,
        List<PipelineComponentRegistration> components,
        List<string> jobTypes)
    {
        IReadOnlyCollection<string> Names(Func<PackRegistration, IEnumerable<string>> fromPack, PipelineComponentKind kind) =>
            all.SelectMany(fromPack).Concat(components.Where(c => c.Kind == kind).Select(c => c.Name)).Distinct(StringComparer.Ordinal).ToList();

        var invalidSchemas = JsonSchemaCheck.Problems(pack.Schemas);

        return new PackCatalog
        {
            Guards = Names(p => p.Guards, PipelineComponentKind.Guard),
            Handlers = Names(p => p.Handlers, PipelineComponentKind.StageHandler),
            Tools = Names(p => p.Tools, PipelineComponentKind.Tool),
            ToolTiers = ToolTiers(all),
            ExternalTools = [.. all.SelectMany(p => p.ExternalTools).Distinct(StringComparer.Ordinal)],
            JobTypes = [.. all.SelectMany(p => p.JobTypes).Concat(jobTypes).Distinct(StringComparer.Ordinal)],
            Settings = [.. pack.Settings],
            Schemas = [.. pack.Schemas.Keys],
            InvalidSchemas = invalidSchemas,
            ProducedArtifacts = [.. all.SelectMany(p => p.ProducedArtifacts).Distinct(StringComparer.Ordinal)],
            Prompts = pack.Prompts.Count == 0 ? null : pack.Prompts,
            ContextNames = [.. pack.ContextNames],
        };
    }

    /// <summary>FR-358: every pack-registered tool's tier (the highest, if two packs name one tool).</summary>
    private static Dictionary<string, ToolTier> ToolTiers(List<PackRegistration> all)
    {
        var tiers = new Dictionary<string, ToolTier>(StringComparer.Ordinal);
        foreach (var (tool, tier) in all.SelectMany(p => p.ToolTiers))
        {
            tiers[tool] = tiers.TryGetValue(tool, out var earlier) && earlier > tier ? earlier : tier;
        }

        return tiers;
    }

    private static LoadedPipelineDefinition Load(PackDefinitionSource source, PackCatalog catalog)
    {
        var result = PipelineDefinitionLoader.ParseAndValidate(source.Yaml, catalog);
        if (result.Definition is not { } definition)
        {
            return new LoadedPipelineDefinition(source.PackId, source.Name, null, null, null, result.Errors);
        }

        var canonical = DefinitionHash.CanonicalJson(definition);
        return new LoadedPipelineDefinition(source.PackId, source.Name, definition, DefinitionHash.Compute(definition), canonical, result.Errors);
    }

    /// <summary>
    /// FR-352, D-0.8.0-19: a project-scope history is shared by (project, key) across pipelines, so every pipeline that
    /// declares a project-scope key declares it with the same <c>format</c> and the same schema (by content, as schemas are
    /// per pack). Each definition after the first that differs gets <c>DEF_SCOPE_INPUT</c> at <c>artifacts.&lt;key&gt;</c>,
    /// naming both pipelines.
    /// </summary>
    private static List<LoadedPipelineDefinition> RejectScopeMismatches(
        IReadOnlyList<LoadedPipelineDefinition> definitions, IReadOnlyList<PackRegistration> registrations)
    {
        var schemasByPack = registrations.ToDictionary(r => r.PackId, r => r.Schemas, StringComparer.Ordinal);
        string? SchemaOf(string packId, string? schema) =>
            schema is null ? null : schemasByPack.GetValueOrDefault(packId)?.GetValueOrDefault(schema) ?? schema;

        var first = new Dictionary<string, (string Pipeline, ArtifactFormat Format, string? Schema)>(StringComparer.Ordinal);
        var result = new List<LoadedPipelineDefinition>(definitions.Count);
        foreach (var loaded in definitions)
        {
            if (loaded.Definition is not { } definition)
            {
                result.Add(loaded);
                continue;
            }

            var errors = new List<DefinitionError>();
            foreach (var artifact in definition.Artifacts.Where(a => a.Scope == ArtifactScope.Project))
            {
                var schema = SchemaOf(loaded.PackId, artifact.Schema);
                if (!first.TryGetValue(artifact.Key, out var earlier))
                {
                    first[artifact.Key] = (definition.Pipeline, artifact.Format, schema);
                }
                else if (earlier.Format != artifact.Format || !string.Equals(earlier.Schema, schema, StringComparison.Ordinal))
                {
                    errors.Add(new DefinitionError(DefinitionErrorCodes.ScopeInput, $"artifacts.{artifact.Key}",
                        $"Project-scope artifact '{artifact.Key}' is declared by pipelines '{earlier.Pipeline}' and '{definition.Pipeline}' "
                        + "with a different format or schema; pipelines sharing a project-scope key share its history, so they must declare it the same way."));
                }
            }

            result.Add(errors.Count == 0 ? loaded : loaded with { Errors = [.. loaded.Errors, .. errors] });
        }

        return result;
    }

    /// <summary>A pipeline id is unique across packs (§4.49): every definition after the first with an id gets
    /// <c>DEF_DUPLICATE_ID</c> at <c>pipeline</c>.</summary>
    private static List<LoadedPipelineDefinition> RejectDuplicateIds(IReadOnlyList<LoadedPipelineDefinition> definitions)
    {
        var seen = new Dictionary<string, LoadedPipelineDefinition>(StringComparer.Ordinal);
        var result = new List<LoadedPipelineDefinition>(definitions.Count);
        foreach (var loaded in definitions)
        {
            if (loaded.Definition is { Pipeline.Length: > 0 } definition)
            {
                if (seen.TryGetValue(definition.Pipeline, out var first))
                {
                    var error = new DefinitionError(DefinitionErrorCodes.DuplicateId, "pipeline",
                        $"Pipeline '{definition.Pipeline}' is already defined by {first.PackId}/{first.Name}.");
                    result.Add(loaded with { Errors = [.. loaded.Errors, error] });
                    continue;
                }

                seen[definition.Pipeline] = loaded;
            }

            result.Add(loaded);
        }

        return result;
    }
}
