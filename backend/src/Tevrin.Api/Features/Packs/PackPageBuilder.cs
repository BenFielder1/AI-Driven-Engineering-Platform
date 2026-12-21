using Tevrin.Domain.Entities;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-626: what the summary is built from. <see cref="Names"/> are the official names the pack compiles against (with an
/// official origin's kept pipeline ids and built-ins, FR-624); <see cref="Registered"/> the registered definitions of an
/// official pack's pipelines, by key (its graphs come from what runs, not from compiling it as a user pack);
/// <see cref="OriginPackId"/> the official pack id it follows or was copied from (its built-ins are the locked parts).
/// </summary>
public sealed record PackPageInput(PackSourceDto Source, string Title, string? Purpose, UserPackContent Content, OfficialPackNames Names)
{
    public uint? Version { get; init; }

    public string? OriginPackId { get; init; }

    public IReadOnlyList<PackSecretState> Secrets { get; init; } = [];

    public IReadOnlyDictionary<string, PipelineDefinition> Registered { get; init; } = new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal);

    public PackCopyDto? Copy { get; init; }
}

/// <summary>
/// FR-626 (1.1.0): the Pack page summary from a pack's current content. Pure. A pack of the project's own and a copy are
/// compiled once (<see cref="UserPackCompiler"/>: each pipeline's definition and problems, each rule's); an official pack
/// uses its registered definitions. Graphs are FR-449's (<see cref="DefinitionGraph"/>); gates come from the graphs'
/// gate nodes; an agent's role card lists what the pipelines give it to read and write; rules are in words
/// (<see cref="RuleWords"/>); secrets are the pack's declared ones and every one its tools and data sources name
/// (<see cref="PackSecretUses"/>); built-ins (FR-622) are the origin's that its pipelines name.
/// </summary>
public static class PackPageBuilder
{
    public static PackPageDto Build(PackPageInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var content = input.Content;
        IReadOnlyDictionary<string, PipelineDefinition> definitions;
        UserPackCompilation? compiled = null;
        if (input.Source == PackSourceDto.Official)
        {
            definitions = input.Registered;
        }
        else
        {
            compiled = UserPackCompiler.Compile(content, slug: null, input.Names, cancellationToken);
            definitions = compiled.Definitions;
        }

        var pipelines = new List<PackPagePipelineDto>();
        var gates = new List<PackPageGateDto>();
        foreach (var pipeline in content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var graph = definitions.TryGetValue(pipeline.Key, out var definition) ? DefinitionGraphDtoMapper.ToDto(DefinitionGraph.From(definition)) : null;
            var errors = compiled?.DiagnosticsOf(pipeline.Key).Count ?? (graph is null ? 1 : 0);
            pipelines.Add(new PackPagePipelineDto(pipeline.Key, pipeline.Title, graph, errors));
            gates.AddRange((graph?.Nodes ?? []).Where(n => n.Gate is not null).Select(n => new PackPageGateDto(pipeline.Key, n.StageId ?? n.Id, n.Title, n.Gate!)));
        }

        var artifacts = content.Artifacts.OrderBy(a => a.Key, StringComparer.Ordinal)
            .Select(a => new PackPageArtifactDto(a.Key, a.Title, a.Format, a.Scope, a.Approval, a.Input))
            .ToList();
        var rules = content.Rules.OrderBy(r => r.Key, StringComparer.Ordinal)
            .Select(r => (Rule: r, Words: RuleWords.Describe(r.Key, r.Type, r.Definition)))
            .ToList();
        var tools = content.Tools.OrderBy(t => t.Key, StringComparer.Ordinal)
            .Select(t => new PackPageToolDto(t.Key, t.Title, t.Description, t.Method.ToUpperInvariant(), PackSecretHosts.HostOf(t.Url), t.Tier))
            .ToList();
        var hosts = tools.Select(t => t.Host).OfType<string>()
            .Concat(rules.SelectMany(r => r.Words.Hosts))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        return new PackPageDto(
            input.Source,
            input.Title,
            input.Purpose,
            input.Version,
            pipelines,
            RoleCards(content, definitions, input.OriginPackId),
            gates,
            [.. artifacts.Where(a => a.Input || a.Scope == ArtifactScope.Project)],
            artifacts,
            [.. rules.Select(r => new PackPageRuleDto(r.Rule.Key, r.Rule.Title, r.Rule.Type, r.Words.Sentences, r.Words.Hosts))],
            tools,
            hosts,
            Secrets(content),
            BuiltIns(content, input.OriginPackId),
            input.Copy,
            compiled is null ? null : Draft(content, compiled, input.Secrets));
    }

    /// <summary>Each agent with what the pipelines give it: the model and provider of its first stage when it has no
    /// choice of its own, the artefacts it reads and writes.</summary>
    private static List<PackRoleCardDto> RoleCards(
        UserPackContent content, IReadOnlyDictionary<string, PipelineDefinition> definitions, string? originPackId)
    {
        var uses = new Dictionary<string, (string? Model, Engine.Domain.Entities.LlmProvider? Provider, SortedSet<string> Reads, SortedSet<string> Writes)>(StringComparer.Ordinal);
        void Use(string name, string? model, Engine.Domain.Entities.LlmProvider? provider, IEnumerable<string> inputs, string? output)
        {
            // An official definition names a prompt by its registry name, <pack>.<agent>.
            var key = originPackId is not null && name.StartsWith(originPackId + ".", StringComparison.Ordinal) ? name[(originPackId.Length + 1)..] : name;
            if (!uses.TryGetValue(key, out var use))
            {
                use = (model, provider, new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
                uses[key] = use;
            }

            use.Reads.UnionWith(inputs);
            if (output is not null)
            {
                use.Writes.Add(output);
            }
        }

        foreach (var definition in definitions.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => d.Value))
        {
            foreach (var stage in definition.AllStages)
            {
                if (stage.Agent is { } agent)
                {
                    Use(agent.Prompt ?? agent.Key, agent.Model, agent.Provider, stage.Inputs, stage.Output);
                }

                foreach (var binding in stage.Agents)
                {
                    Use(binding.Prompt ?? binding.Key, null, null, binding.Inputs, binding.Output);
                }
            }
        }

        return
        [
            .. content.Agents.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a =>
            {
                var use = uses.GetValueOrDefault(a.Key);
                var (model, provider) = a.Model is not null ? (a.Model, a.Provider) : (use.Model, use.Provider);
                return new PackRoleCardDto(a.Key, a.Title, a.Description, model, provider, a.Tools, [.. use.Reads ?? []], [.. use.Writes ?? []]);
            }),
        ];
    }

    /// <summary>The declared secrets and every one a tool or data source names, with who provides it and its hosts.</summary>
    private static List<PackPageSecretDto> Secrets(UserPackContent content)
    {
        var uses = PackSecretUses.Of(content.Tools, content.Rules);
        var declared = content.Secrets.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return
        [
            .. declared.Keys.Union(PackSecretUses.Names(uses), StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(name =>
            {
                var secret = declared.GetValueOrDefault(name);
                return new PackPageSecretDto(name, secret?.Description, Stored(secret?.ProvidedBy), PackSecretHosts.HostsUsing(uses, name));
            }),
        ];
    }

    private static PackSecretProvider Stored(UserPackSecretProvider? provider) => provider switch
    {
        UserPackSecretProvider.Either => PackSecretProvider.Either,
        UserPackSecretProvider.Consumer => PackSecretProvider.Consumer,
        _ => PackSecretProvider.Publisher,
    };

    /// <summary>FR-622: the origin's built-ins its pipelines still name, as the builder's locked parts.</summary>
    private static List<PackBuiltInDto> BuiltIns(UserPackContent content, string? originPackId)
    {
        if (originPackId is null)
        {
            return [];
        }

        var names = PackBuiltIns.Of(originPackId).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        bool Named(string name) => content.Pipelines.Any(p => (p.Yaml ?? string.Empty).Contains(name, StringComparison.Ordinal)
            || (p.Canvas ?? string.Empty).Contains(name, StringComparison.Ordinal));
        return [.. UserPackRuleEndpoints.BuiltIns.Where(b => names.Contains(b.Name) && Named(b.Name))];
    }

    /// <summary>FR-626: what a draft still needs, as sentences.</summary>
    private static PackDraftStatusDto Draft(UserPackContent content, UserPackCompilation compiled, IReadOnlyList<PackSecretState> secrets)
    {
        var missing = new List<string>();
        if (content.Pipelines.Count == 0)
        {
            missing.Add("Add a pipeline: the pack has none yet.");
        }

        foreach (var pipeline in content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (compiled.DiagnosticsOf(pipeline.Key).Count is var count and > 0)
            {
                missing.Add($"Pipeline '{pipeline.Title}' has {Problems(count)} to fix.");
            }
        }

        foreach (var rule in compiled.RuleDiagnostics.GroupBy(d => d.Rule, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var title = content.Rules.FirstOrDefault(r => r.Key == rule.Key)?.Title ?? rule.Key;
            missing.Add($"Rule '{title}' has {Problems(rule.Count())} to fix.");
        }

        var byName = secrets.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var uses = PackSecretUses.Of(content.Tools, content.Rules);
        foreach (var name in PackSecretUses.Names(uses))
        {
            if (byName.GetValueOrDefault(name) is not { HasValue: true } state)
            {
                missing.Add($"Secret '{name}' has no value.");
            }
            else if (PackSecretHosts.Unconfirmed(uses, name, state.ConfirmedHosts) is { Count: > 0 } unconfirmed)
            {
                missing.Add($"Secret '{name}' isn't confirmed for {string.Join(", ", unconfirmed)}.");
            }
        }

        return new PackDraftStatusDto(compiled.CanRun, missing.Count == 0, missing);
    }

    private static string Problems(int count) => count == 1 ? "1 problem" : $"{count} problems";
}
