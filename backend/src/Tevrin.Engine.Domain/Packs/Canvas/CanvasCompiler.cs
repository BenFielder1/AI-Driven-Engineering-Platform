using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>
/// The outcome of compiling a canvas document: the definition when the document has no canvas diagnostics, the
/// diagnostics, and the node each stage came from (a flow node gives several stages).
/// </summary>
public sealed record CanvasCompilation(
    PipelineDefinition? Definition,
    IReadOnlyList<CanvasDiagnostic> Diagnostics,
    IReadOnlyDictionary<string, string> StageNodes)
{
    public bool IsValid => Definition is not null && Diagnostics.Count == 0;

    /// <summary>
    /// A definition problem (the validator's or the user-pack rules') as a canvas diagnostic: its path stays the
    /// definition's, and the node is the one the path's top-level stage (<c>stages[i]…</c>) came from, when there is one.
    /// </summary>
    public CanvasDiagnostic FromDefinition(DefinitionError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new CanvasDiagnostic(error.Code, error.Path, error.Message) { NodeId = NodeOf(error.Path) };
    }

    /// <summary>The node of the top-level stage a definition path starts with (<c>stages[2].gate</c> → that stage's node).</summary>
    public string? NodeOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Definition is null || !path.StartsWith("stages[", StringComparison.Ordinal))
        {
            return null;
        }

        var close = path.IndexOf(']', StringComparison.Ordinal);
        return close > 7
            && int.TryParse(path.AsSpan(7, close - 7), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index)
            && index < Definition.Stages.Count
                ? StageNodes.GetValueOrDefault(Definition.Stages[index].Id)
                : null;
    }
}

/// <summary>
/// FR-460, §4.106 (1.0.0): compiles a canvas document to a pipeline definition. Pure and deterministic; positions only
/// break ties, so moving a node never changes the definition (§4.104).
/// <list type="bullet">
/// <item>Checks first (<see cref="CanvasAnalysis"/>): node settings, edges, then structure (<see cref="CanvasCodes"/>). With
/// any diagnostic there is no definition.</item>
/// <item>Stages are emitted in topological order of <c>success</c> edges, ties by <c>y</c>, then <c>x</c>, then id; the
/// valid success graph is one path from the start to the completed end, so the linear default carries the run.</item>
/// <item><c>agent</c> → an agent stage: <c>agent: { key, prompt: key, model, tools }</c> with the agent component's model and
/// tools (a stage offers an agent only its own tools, FR-453); validators and veto agents bound under <c>agents:</c> with
/// job type <c>user-agent.&lt;stage&gt;.&lt;agent&gt;</c> and the component's tools; <c>validate: [{ agent }]</c>;
/// <c>onInvalid</c> → <c>on_invalid: { retry_with_feedback: true, max_attempts, then }</c>; <c>veto: [{ agent }]</c> with
/// <c>on_veto</c> to the veto edge's target, or <c>end: vetoed</c>; <c>toolPolicy</c> → <c>tool_policy</c> (bindings too).</item>
/// <item>FR-513 (M95): a validator, veto or requirement <c>{ rule }</c> → <c>validate: [{ rule }]</c>, <c>veto: [{ rule }]</c>,
/// <c>requires: [{ rule }]</c>, in the node's order. <c>compute</c> and <c>fetch</c> (FR-515, FR-516) → a handler stage
/// <c>compute: &lt;key&gt;</c> or <c>fetch: &lt;key&gt;</c> with <c>inputs</c>, <c>output</c> and <c>requires</c>. The artefacts the
/// named rules read are declared with the rest.</item>
/// <item><c>gate</c> → a stage that is only an approval: <c>gate: { type, modes, approves, description }</c>, and its
/// reject edge → <c>on_reject: { to, max_iterations }</c> (<see cref="CanvasDocument.DefaultRejectCap"/> by default).</item>
/// <item><c>flow</c> → <see cref="FlowCompiler"/>'s stages (a map's <c>max_items</c> from the flow, ≤ 200).</item>
/// <item><c>end</c> → a status with <c>generic: completed</c> or <c>failed</c>. Every stage's status is its id, active.</item>
/// <item>Artefacts: the templates the nodes name, in key order. Triggers: <c>manual</c>, <c>webhook</c> (only when the
/// start reads an <c>input: true</c> artefact, which it then takes) and <c>schedule</c>. Approval modes: those the gates
/// use, else <c>strict</c>; the default is the first of them (strict, advisory, autonomous order).</item>
/// </list>
/// </summary>
public static class CanvasCompiler
{
    /// <summary>Reads, then compiles, stored canvas JSON (<see cref="CanvasDocumentReader"/>).</summary>
    public static CanvasCompilation Compile(string? canvasJson, UserPackContent content, string pipelineId, string title)
    {
        var read = CanvasDocumentReader.Read(canvasJson);
        // A node or edge of the wrong shape is left out by the reader, so the structure isn't checked until it reads.
        return read.Document is null || read.Diagnostics.Count > 0
            ? new CanvasCompilation(null, read.Diagnostics, Empty)
            : Compile(read.Document, content, pipelineId, title);
    }

    public static CanvasCompilation Compile(CanvasDocument document, UserPackContent content, string pipelineId, string title)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(pipelineId);
        ArgumentNullException.ThrowIfNull(title);
        var analysis = new CanvasAnalysis(document, content);
        return analysis.Diagnostics.Count > 0
            ? new CanvasCompilation(null, analysis.Diagnostics, Empty)
            : new Emitter(analysis, content).Emit(pipelineId, title);
    }

    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>(StringComparer.Ordinal);

    private sealed class Emitter(CanvasAnalysis analysis, UserPackContent content)
    {
        private readonly Dictionary<string, string> _stageNodes = new(StringComparer.Ordinal);

        public CanvasCompilation Emit(string pipelineId, string title)
        {
            var stages = new List<StageDefinition>();
            var statuses = new List<StatusDefinition>();
            foreach (var node in Order())
            {
                switch (node.Type)
                {
                    case CanvasNodeType.Agent:
                        Add(stages, statuses, node, [AgentStage(node)]);
                        break;
                    case CanvasNodeType.Gate:
                        Add(stages, statuses, node, [GateStage(node)]);
                        break;
                    case CanvasNodeType.Compute or CanvasNodeType.Fetch:
                        Add(stages, statuses, node, [RuleStage(node)]);
                        break;
                    case CanvasNodeType.Flow:
                        var flow = analysis.Flows[node.Id];
                        Add(stages, null, node, flow.Stages);
                        statuses.AddRange(flow.Statuses);
                        break;
                    default:
                        statuses.Add(new StatusDefinition(node.Id, node.Data.Status!.Value));
                        break;
                }
            }

            var start = analysis.Start!;
            var input = analysis.InputsOf(start).FirstOrDefault(k => analysis.Template(k) is { Input: true });
            var options = input is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal) { [PipelineTrigger.InputOption] = input };
            List<PipelineTrigger> triggers = [PipelineTrigger.Manual];
            if (input is not null)
            {
                triggers.Add(new PipelineTrigger(TriggerKind.Webhook, options));
            }

            triggers.Add(new PipelineTrigger(TriggerKind.Schedule, options));
            var gateModes = analysis.Nodes.Select(n => n.Node).Where(n => n.Type == CanvasNodeType.Gate).SelectMany(n => n.Data.Modes).Distinct().Order().ToList();
            List<ApprovalMode> modes = gateModes.Count == 0 ? [ApprovalMode.Strict] : gateModes;
            var definition = new PipelineDefinition
            {
                Pipeline = pipelineId,
                Version = 1,
                Title = title,
                Triggers = triggers,
                ApprovalModes = modes,
                DefaultApprovalMode = modes[0],
                Start = [EntryOf(start)],
                Artifacts = [.. ArtefactKeys().Order(StringComparer.Ordinal).Select(k => Artifact(analysis.Template(k)!))],
                Statuses = statuses,
                Stages = stages,
            };
            return new CanvasCompilation(definition, [], _stageNodes);
        }

        /// <summary>Adds a node's stages (and, unless <paramref name="statuses"/> is <c>null</c> because a flow brings its own,
        /// each stage's active status), recording the node of every stage and branch stage.</summary>
        private void Add(List<StageDefinition> stages, List<StatusDefinition>? statuses, CanvasNode node, IReadOnlyList<StageDefinition> emitted)
        {
            foreach (var stage in emitted)
            {
                stages.Add(stage);
                statuses?.Add(new StatusDefinition(stage.Status, GenericRunStatus.Active));
                foreach (var each in stage.WithBranchStages())
                {
                    _stageNodes[each.Id] = node.Id;
                }
            }
        }

        /// <summary>Kahn's order over success edges; among the nodes ready at once, the smallest (y, x, id) goes first.</summary>
        private List<CanvasNode> Order()
        {
            var nodes = analysis.Nodes.Select(n => n.Node).ToList();
            var incoming = nodes.ToDictionary(n => n.Id, n => analysis.Success.Count(e => e.Target == n.Id), StringComparer.Ordinal);
            var ready = nodes.Where(n => incoming[n.Id] == 0).ToList();
            var order = new List<CanvasNode>();
            while (ready.Count > 0)
            {
                var next = ready.OrderBy(n => n.Position.Y).ThenBy(n => n.Position.X).ThenBy(n => n.Id, StringComparer.Ordinal).First();
                ready.Remove(next);
                order.Add(next);
                foreach (var edge in analysis.Success.Where(e => e.Source == next.Id))
                {
                    if (--incoming[edge.Target] == 0)
                    {
                        ready.Add(analysis.Find(edge.Target)!);
                    }
                }
            }

            return order;
        }

        private StageDefinition AgentStage(CanvasNode node)
        {
            var data = node.Data;
            var agent = Agent(data.Agent!);
            var policy = data.ToolPolicy is { } tier ? new ToolPolicyDefinition(tier) : null;
            var inputs = data.Inputs.Distinct(StringComparer.Ordinal).ToList();
            var bound = data.CheckAgents.Distinct(StringComparer.Ordinal)
                .Select(k => new AgentBindingDefinition(k, UserPackAgents.JobTypeOf(node.Id, k), null, inputs, null, Agent(k).Tools) { ToolPolicy = policy })
                .ToList();
            OnVetoDefinition? onVeto = null;
            if (data.Veto.Count > 0)
            {
                var edge = analysis.Veto.FirstOrDefault(e => e.Source == node.Id);
                onVeto = edge is null || analysis.Find(edge.Target) is { Type: CanvasNodeType.End }
                    ? OnVetoDefinition.EndVetoed
                    : new OnVetoDefinition(EntryOf(analysis.Find(edge.Target)!));
            }

            return Stage(node) with
            {
                Agent = new AgentStageDefinition(agent.Key, agent.Key, agent.Model, agent.Tools, EngineJobTypes.AgentRun),
                Inputs = inputs,
                Output = data.Output,
                Agents = bound,
                Requires = Requires(data),
                Validate = [.. data.Validators.Distinct().Select(c => new StageValidation(null) { Agent = c.Agent, Rule = c.Rule })],
                OnInvalid = data.OnInvalid is { } invalid ? new OnInvalidPolicy(true, invalid.Retry, invalid.Then) : null,
                Veto = [.. data.Veto.Distinct().Select(c => new VetoDefinition(null, c.Agent) { Rule = c.Rule })],
                OnVeto = onVeto,
                ToolPolicy = policy,
            };
        }

        /// <summary>FR-515, FR-516: a compute or fetch node → a handler stage naming its rule (<c>compute: &lt;key&gt;</c>,
        /// <c>fetch: &lt;key&gt;</c>), with its inputs (<see cref="CanvasAnalysis.InputsOf"/>), output and requirements.</summary>
        private StageDefinition RuleStage(CanvasNode node)
        {
            var type = node.Type == CanvasNodeType.Fetch ? Packs.UserPackRuleType.Fetch : Packs.UserPackRuleType.Compute;
            return Stage(node) with
            {
                Handler = RuleHandlers.Name(type, node.Data.Rule!),
                Requires = Requires(node.Data),
                Inputs = [.. analysis.InputsOf(node).Distinct(StringComparer.Ordinal)],
                Output = node.Data.Output,
            };
        }

        /// <summary>FR-513: a node's <c>requires</c> rules, as <c>requires: [{ rule }]</c>.</summary>
        private static List<StageRequirement> Requires(CanvasNodeData data) =>
            [.. data.Requires.Select(c => c.Rule).OfType<string>().Distinct(StringComparer.Ordinal).Select(r => new RuleRequirement(r))];

        private StageDefinition GateStage(CanvasNode node)
        {
            var data = node.Data;
            var reject = analysis.Reject.FirstOrDefault(e => e.Source == node.Id);
            return Stage(node) with
            {
                Gate = new StageGate(data.GateType!, [.. data.Modes.Distinct()], data.Approves, false, data.Description),
                OnReject = reject is null
                    ? null
                    : new RejectTransition(EntryOf(analysis.Find(reject.Target)!), IterationCap.Fixed(reject.MaxIterations ?? CanvasDocument.DefaultRejectCap)),
            };
        }

        private static StageDefinition Stage(CanvasNode node) =>
            new() { Id = node.Id, Title = node.Data.Title ?? KeyWords.Humanise(node.Id), Status = node.Id };

        private string EntryOf(CanvasNode node) =>
            node.Type == CanvasNodeType.Flow ? analysis.Flows[node.Id].EntryStageId! : node.Id;

        private UserPackAgent Agent(string key) => content.Agents.First(a => string.Equals(a.Key, key, StringComparison.Ordinal));

        private HashSet<string> ArtefactKeys()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            keys.UnionWith(analysis.RuleArtefacts()); // FR-513: what the named rules read must be declared
            foreach (var node in analysis.Nodes.Select(n => n.Node))
            {
                var data = node.Data;
                keys.UnionWith(analysis.InputsOf(node));
                keys.UnionWith(data.BranchOutputs.Values);
                foreach (var key in new[] { data.Output, data.Approves, data.BranchOutput })
                {
                    if (key is not null)
                    {
                        keys.Add(key);
                    }
                }
            }

            return keys;
        }

        private static ArtifactDefinition Artifact(UserPackArtifactTemplate template)
        {
            var json = template.Format == UserPackArtifactFormat.Json;
            return new ArtifactDefinition(
                template.Key,
                template.Title,
                json ? ArtifactFormat.Json : ArtifactFormat.Markdown,
                json && template.Schema is not null ? UserPackAgents.SchemaNameOf(template.Key) : null,
                template.Approval,
                template.Cascade)
            {
                Input = template.Input,
                Scope = template.Scope,
            };
        }
    }
}
