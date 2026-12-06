using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// §4.103 (1.0.0): a component key in use by a pipeline can't be deleted, and FR-453, FR-454, FR-458 show which pipelines
/// use it. Which of a pack's <c>yaml</c> pipelines use an agent (a stage's or binding's key or prompt), an artefact
/// template (a declared artefact) or a tool (an agent's <c>tools</c>); a pipeline that doesn't parse uses nothing. A
/// <c>canvas</c> pipeline (M92) uses what its nodes name, read from the document even when it doesn't compile: agents
/// (a node's agent, validators and veto agents, and the agents of the flows it places), flows, artefact templates, and
/// the tools of those agents (the compiler offers each agent its own tools). An agent a flow arranges is used by that
/// flow (FR-458), and a tool an agent may call by that agent (FR-455). A rule (FR-513, M94) is used by the <c>yaml</c>
/// pipelines that name it (<c>rule:</c> in <c>validate</c>, <c>requires</c>, <c>veto</c>, a conversation's <c>stop</c> or an
/// aggregate's <c>disagreement</c>, and <c>compute:</c> or <c>fetch:</c> where a handler is), and (M95) by the <c>canvas</c>
/// pipelines whose nodes name it (a validator, veto or requirement <c>{ rule }</c>, a Compute or Data source node's rule).
/// </summary>
public static class UserPackUsage
{
    /// <summary>The keys of the pipelines that use component <paramref name="key"/> of <paramref name="kind"/>, in key order.</summary>
    public static IReadOnlyList<string> PipelinesUsing(UserPackContent content, PackComponentKind kind, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return UsersOf(content).PipelinesOf(kind, key);
    }

    /// <summary>
    /// Everything that uses each component of <paramref name="content"/>, in one pass: every pipeline is parsed once and
    /// every flow's settings read once.
    /// </summary>
    public static UserPackUsers UsersOf(UserPackContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var users = new UserPackUsers();
        foreach (var pipeline in content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (pipeline.Mode == UserPackPipelineMode.Canvas)
            {
                AddCanvas(users, content, pipeline);
                continue;
            }

            if (pipeline.Mode != UserPackPipelineMode.Yaml || string.IsNullOrWhiteSpace(pipeline.Yaml)
                || PipelineDefinitionLoader.Parse(pipeline.Yaml).Definition is not { } definition)
            {
                continue;
            }

            var agents = new HashSet<string>(StringComparer.Ordinal);
            var tools = new HashSet<string>(StringComparer.Ordinal);
            foreach (var stage in definition.AllStages)
            {
                if (stage.Agent is { } agent)
                {
                    agents.Add(agent.Key);
                    if (agent.Prompt is { } prompt)
                    {
                        agents.Add(prompt);
                    }

                    tools.UnionWith(agent.Tools);
                }

                foreach (var binding in stage.Agents)
                {
                    agents.Add(binding.Key);
                    if (binding.Prompt is { } prompt)
                    {
                        agents.Add(prompt);
                    }

                    tools.UnionWith(binding.Tools);
                }
            }

            users.AddPipeline(PackComponentKind.Agent, agents, pipeline.Key);
            users.AddPipeline(PackComponentKind.ArtifactTemplate, definition.Artifacts.Select(a => a.Key), pipeline.Key);
            users.AddPipeline(PackComponentKind.Tool, tools, pipeline.Key);
            users.AddPipeline(PackComponentKind.Rule, UserPackRules.NamedBy(definition), pipeline.Key);
        }

        foreach (var flow in content.Flows.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            users.AddOther(PackComponentKind.Agent, UserPackFlows.AgentsOf(flow), $"flow {flow.Key}");
        }

        foreach (var agent in content.Agents.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            users.AddOther(PackComponentKind.Tool, agent.Tools, $"agent {agent.Key}");
        }

        return users;
    }

    private static void AddCanvas(UserPackUsers users, UserPackContent content, UserPackPipeline pipeline)
    {
        if (CanvasDocumentReader.Read(pipeline.Canvas).Document is not { } document)
        {
            return;
        }

        var flowKeys = document.Nodes.Select(n => n.Type == CanvasNodeType.Flow ? n.Data.Flow : null).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var agents = document.Nodes
            .Where(n => n.Type == CanvasNodeType.Agent) // only an agent node runs an agent or has validators and veto agents
            .SelectMany(n => (n.Data.Agent is { } a ? [a] : Array.Empty<string>()).Concat(n.Data.CheckAgents))
            .Concat(content.Flows.Where(f => flowKeys.Contains(f.Key)).SelectMany(UserPackFlows.AgentsOf))
            .ToHashSet(StringComparer.Ordinal);
        var rules = document.Nodes.SelectMany(n => n.RuleKeys).ToHashSet(StringComparer.Ordinal);

        // The compiled definition also declares the artefacts its rules read (M95), so those are used as a yaml pipeline's are.
        var ruleTemplates = content.Rules.Where(r => rules.Contains(r.Key))
            .Select(r => RuleParser.Parse(r.Key, r.Type, r.Definition).Rule)
            .SelectMany(r => r?.Inputs?.Entries ?? [])
            .Select(i => i.Artifact)
            .OfType<string>();
        var templates = document.Nodes.SelectMany(n =>
            n.Data.Inputs.Concat(n.Data.BranchOutputs.Values).Concat(new[] { n.Data.Output, n.Data.Approves, n.Data.BranchOutput }.OfType<string>()))
            .Concat(ruleTemplates);
        var tools = content.Agents.Where(a => agents.Contains(a.Key)).SelectMany(a => a.Tools);
        users.AddPipeline(PackComponentKind.Agent, agents.Order(StringComparer.Ordinal), pipeline.Key);
        users.AddPipeline(PackComponentKind.ArtifactTemplate, templates, pipeline.Key);
        users.AddPipeline(PackComponentKind.Tool, tools, pipeline.Key);
        users.AddPipeline(PackComponentKind.Flow, flowKeys, pipeline.Key);
        users.AddPipeline(PackComponentKind.Rule, rules.Order(StringComparer.Ordinal), pipeline.Key);
    }
}

/// <summary>
/// What uses each component of a user pack (<see cref="UserPackUsage.UsersOf"/>). <see cref="Of"/> lists the pipelines'
/// keys in key order, then the flows as <c>flow &lt;key&gt;</c> and the agents as <c>agent &lt;key&gt;</c>, each in key
/// order: the list a refused delete names (§4.103).
/// </summary>
public sealed class UserPackUsers
{
    private readonly Dictionary<(PackComponentKind Kind, string Key), List<string>> _pipelines = [];
    private readonly Dictionary<(PackComponentKind Kind, string Key), List<string>> _others = [];

    /// <summary>The keys of the pipelines that use component <paramref name="key"/> of <paramref name="kind"/>, in key order.</summary>
    public IReadOnlyList<string> PipelinesOf(PackComponentKind kind, string key) =>
        _pipelines.TryGetValue((kind, key), out var users) ? [.. users] : [];

    /// <summary>Everything that uses component <paramref name="key"/> of <paramref name="kind"/>: pipelines, then flows and agents.</summary>
    public IReadOnlyList<string> Of(PackComponentKind kind, string key) =>
        [.. PipelinesOf(kind, key), .. _others.TryGetValue((kind, key), out var users) ? users : []];

    internal void AddPipeline(PackComponentKind kind, IEnumerable<string> keys, string pipeline) => Add(_pipelines, kind, keys, pipeline);

    internal void AddOther(PackComponentKind kind, IEnumerable<string> keys, string user) => Add(_others, kind, keys, user);

    // Users arrive in key order, once each; a component a user names twice is listed once.
    private static void Add(Dictionary<(PackComponentKind Kind, string Key), List<string>> into, PackComponentKind kind, IEnumerable<string> keys, string user)
    {
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            if (!into.TryGetValue((kind, key), out var users))
            {
                into[(kind, key)] = users = [];
            }

            users.Add(user);
        }
    }
}
