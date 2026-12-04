using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-458: where a flow is placed in a pipeline. <see cref="StageId"/> is the stage (a canvas node id) the flow becomes;
/// <see cref="Inputs"/> the artefacts its agents read and <see cref="Output"/> the artefact it produces (a conversation's
/// transcript, a map's item collection, the chosen variant, the aggregator's answer). An <c>ensemble</c> also needs
/// <see cref="BranchOutput"/>, the artefact each isolated agent writes (one version per agent) and the aggregator reads; a
/// <c>debate</c> needs <see cref="BranchOutputs"/>, each branch's own artefact by branch name (parallel branches can't
/// share one), and has no single <see cref="Output"/>.
/// </summary>
public sealed record FlowStageContext(string StageId, IReadOnlyList<string> Inputs, string? Output)
{
    /// <summary>The stage title; the flow's title when <c>null</c>.</summary>
    public string? Title { get; init; }

    public string? BranchOutput { get; init; }

    public IReadOnlyDictionary<string, string> BranchOutputs { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// The stages a flow compiles to, in pipeline order, with a status for each (its id, <c>generic: active</c>, as §4.106
/// gives every stage). The canvas compiler (M92) places them where the flow node is: edges into the node go to
/// <see cref="EntryStageId"/>, edges out of it leave <see cref="ExitStageId"/>. With <see cref="Errors"/> the stages are
/// empty.
/// </summary>
public sealed record FlowCompilation(IReadOnlyList<StageDefinition> Stages, IReadOnlyList<StatusDefinition> Statuses, IReadOnlyList<DefinitionError> Errors)
{
    public bool IsValid => Errors.Count == 0;

    public string? EntryStageId => Stages.Count > 0 ? Stages[0].Id : null;

    public string? ExitStageId => Stages.Count > 0 ? Stages[^1].Id : null;
}

/// <summary>
/// FR-458, §4.105 (1.0.0): compiles a communication flow to the 0.8.0 construct of its kind. Pure; the canvas compiler
/// (FR-460, M92) calls it for each flow node.
/// <list type="table">
/// <item><term>conversation</term><description>a stage with <c>conversation: { participants, opener, max_turns, stop: { phrase } }</c>,
/// its participants bound under <c>agents:</c></description></item>
/// <item><term>debate</term><description><c>parallel: { branches, join: all }</c>, one branch per side, each a list of agent
/// stages (<c>&lt;stage&gt;_&lt;branch&gt;</c>, or <c>…_&lt;n&gt;</c> when a side has several agents) writing the side's
/// artefact</description></item>
/// <item><term>ensemble</term><description>a stage with <c>fan_out: { agents }</c> (the agents bound under <c>agents:</c>), then
/// an agent stage <c>&lt;stage&gt;_aggregate</c> running the aggregator with <c>aggregate: { from: &lt;stage&gt; }</c></description></item>
/// <item><term>map</term><description>a stage with <c>map: { over, agent }</c> and, with a reducer, <c>reduce: { agent }</c>;
/// <c>over</c> is the stage's first input plus the flow's array path</description></item>
/// <item><term>variants</term><description>an agent stage with <c>variants: { count, select: gate | { agent } }</c></description></item>
/// </list>
/// Agent keys in the definition are the pack agents' keys (their prompts are the agents' own), so a pipeline binds each
/// agent once. A fan-out stage must be an agent stage, so the ensemble's first stage has a primary agent keyed by the
/// stage id with the first member's prompt; it never runs (each branch runs its own agent). <c>agents:</c> bindings get
/// the user-agent job type of their stage (<see cref="UserPackAgents.JobTypeOf"/>) and the agent's tools; primaries run
/// as <c>agent.run</c>. A setting error is <see cref="FlowCode"/> at <c>flow.config…</c>.
/// </summary>
public static class FlowCompiler
{
    /// <summary>The diagnostic code of a flow that can't compile (bad settings, an unknown agent, a missing output).</summary>
    public const string FlowCode = "CANVAS_FLOW";

    /// <summary>The suffix of an ensemble's aggregate stage id.</summary>
    public const string AggregateSuffix = "_aggregate";

    public static FlowCompilation Compile(UserPackFlow flow, FlowStageContext context, IReadOnlyList<UserPackAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(agents);
        var byKey = agents.GroupBy(a => a.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var parsed = UserPackFlows.Parse(flow.Kind, flow.Config, byKey.Keys);
        if (!parsed.IsValid)
        {
            return Failed([.. parsed.Errors.Select(e => new DefinitionError(FlowCode, "flow." + (e.Field ?? "config"), e.Message))]);
        }

        var compiler = new Builder(flow, context, byKey);
        return parsed.Config switch
        {
            ConversationFlowConfig c => compiler.Conversation(c),
            DebateFlowConfig d => compiler.Debate(d),
            EnsembleFlowConfig e => compiler.Ensemble(e),
            MapFlowConfig m => compiler.Map(m),
            VariantsFlowConfig v => compiler.Variants(v),
            _ => Failed([new DefinitionError(FlowCode, "flow.kind", "Unknown flow kind.")]),
        };
    }

    private static FlowCompilation Failed(IReadOnlyList<DefinitionError> errors) => new([], [], errors);

    private sealed class Builder(UserPackFlow flow, FlowStageContext context, IReadOnlyDictionary<string, UserPackAgent> agents)
    {
        private string Title => string.IsNullOrWhiteSpace(context.Title) ? flow.Title : context.Title;

        public FlowCompilation Conversation(ConversationFlowConfig config)
        {
            var stage = Stage(context.StageId, Title) with
            {
                Inputs = context.Inputs,
                Output = context.Output,
                Agents = [.. config.Participants.Select(p => Binding(context.StageId, p.Agent))],
                Conversation = new ConversationDefinition(config.Participants, config.Opener)
                {
                    TurnLimit = config.MaxTurns,
                    Stop = config.StopPhrase is null ? null : new ConversationStop(null, config.StopPhrase),
                },
            };
            return Done([stage]);
        }

        public FlowCompilation Debate(DebateFlowConfig config)
        {
            var missing = config.Branches.Where(b => !context.BranchOutputs.ContainsKey(b.Name)).ToList();
            if (missing.Count > 0)
            {
                return Failed([.. missing.Select(b => new DefinitionError(FlowCode, $"flow.branchOutputs.{b.Name}", $"Choose the artefact branch '{b.Name}' writes."))]);
            }

            var branches = new List<IReadOnlyList<StageDefinition>>();
            foreach (var branch in config.Branches)
            {
                var output = context.BranchOutputs[branch.Name];
                var stages = new List<StageDefinition>();
                for (var j = 0; j < branch.Agents.Count; j++)
                {
                    var id = branch.Agents.Count == 1 ? $"{context.StageId}_{branch.Name}" : $"{context.StageId}_{branch.Name}_{j + 1}";
                    stages.Add(AgentStage(id, branch.Agents[j], j == 0 ? context.Inputs : [.. context.Inputs, output], output));
                }

                branches.Add(stages);
            }

            var group = Stage(context.StageId, Title) with { Parallel = new ParallelDefinition(branches) };
            return Done([group]);
        }

        public FlowCompilation Ensemble(EnsembleFlowConfig config)
        {
            if (context.BranchOutput is not { Length: > 0 } branchOutput)
            {
                return Failed([new DefinitionError(FlowCode, "flow.branchOutput", "Choose the artefact each ensemble agent writes.")]);
            }

            var fanOut = Stage(context.StageId, Title) with
            {
                Agent = new AgentStageDefinition(context.StageId, config.Agents[0], null, [], EngineJobTypes.AgentRun),
                Inputs = context.Inputs,
                Output = branchOutput,
                Agents = [.. config.Agents.Select(a => Binding(context.StageId, a))],
                FanOut = new FanOutDefinition(config.Agents, null),
            };
            var aggregate = AgentStage(context.StageId + AggregateSuffix, config.Aggregator, [.. context.Inputs, branchOutput], context.Output) with
            {
                Aggregate = new AggregateDefinition(context.StageId, null),
            };
            return Done([fanOut, aggregate]);
        }

        public FlowCompilation Map(MapFlowConfig config)
        {
            if (context.Inputs.Count == 0)
            {
                return Failed([new DefinitionError(FlowCode, "flow.inputs", "A map runs over its first input; give the flow an input.")]);
            }

            var over = config.Over.Length == 0 ? context.Inputs[0] : $"{context.Inputs[0]}.{config.Over}";
            var bindings = new List<AgentBindingDefinition> { Binding(context.StageId, config.Agent) };
            if (config.Reducer is { } reducer)
            {
                bindings.Add(Binding(context.StageId, reducer));
            }

            var stage = Stage(context.StageId, Title) with
            {
                Inputs = context.Inputs,
                Output = context.Output,
                Agents = bindings,
                Map = new MapDefinition(over, config.Agent, null) { MaxItems = config.MaxItems, MaxParallel = config.MaxParallel },
                Reduce = config.Reducer is null ? null : new ReduceDefinition(config.Reducer, null),
            };
            return Done([stage]);
        }

        public FlowCompilation Variants(VariantsFlowConfig config)
        {
            var stage = AgentStage(context.StageId, config.Agent, context.Inputs, context.Output) with
            {
                Title = Title,
                Agents = config.SelectAgent is { } judge ? [Binding(context.StageId, judge)] : [],
                Variants = new VariantsDefinition(config.Count, config.SelectAgent),
            };
            return Done([stage]);
        }

        private static StageDefinition Stage(string id, string title) => new() { Id = id, Title = title, Status = id };

        private StageDefinition AgentStage(string id, string agentKey, IReadOnlyList<string> inputs, string? output) =>
            Stage(id, agents[agentKey].Title) with
            {
                Agent = new AgentStageDefinition(agentKey, null, null, agents[agentKey].Tools, EngineJobTypes.AgentRun),
                Inputs = [.. inputs.Distinct(StringComparer.Ordinal)],
                Output = output,
            };

        private AgentBindingDefinition Binding(string stageId, string agentKey) =>
            new(agentKey, UserPackAgents.JobTypeOf(stageId, agentKey), null, context.Inputs, null, agents[agentKey].Tools);

        private static FlowCompilation Done(IReadOnlyList<StageDefinition> stages) =>
            new(stages, [.. stages.SelectMany(s => s.WithBranchStages()).Select(s => new StatusDefinition(s.Status, GenericRunStatus.Active))], []);
    }
}
