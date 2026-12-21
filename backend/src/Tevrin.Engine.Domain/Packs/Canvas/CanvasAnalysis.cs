using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>
/// FR-460, §4.106: the checks <see cref="CanvasCompiler"/> runs before it emits a definition. Node settings (ids, the
/// pack's own agents, flows, artefact templates and, FR-513, rules of the right type), then edges (an edge that can't be is reported and left out, so it
/// doesn't also cause structural diagnostics), then the structure of the <c>success</c> graph. One instance per compile.
/// </summary>
internal sealed partial class CanvasAnalysis
{
    private readonly UserPackContent _content;
    private readonly HashSet<string> _agents;
    private readonly Dictionary<string, UserPackRule> _rules;
    private readonly Dictionary<string, UserPackArtifactTemplate> _templates;
    private readonly Dictionary<string, HashSet<string>> _reach = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _edgeIndex = new(StringComparer.Ordinal);

    public CanvasAnalysis(CanvasDocument document, UserPackContent content)
    {
        _content = content;
        _agents = content.Agents.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        _rules = content.Rules.GroupBy(r => r.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _templates = content.Artifacts.GroupBy(a => a.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        for (var i = 0; i < document.Nodes.Count; i++)
        {
            CheckNode(document.Nodes[i], i);
        }

        for (var j = 0; j < document.Edges.Count; j++)
        {
            _edgeIndex.TryAdd(document.Edges[j].Id, j);
            CheckEdge(document.Edges[j], $"edges[{j}]");
        }

        CheckStructure();
    }

    public List<CanvasDiagnostic> Diagnostics { get; } = [];

    /// <summary>The nodes that read, first of each id, in document order, with their index in the document.</summary>
    public List<(CanvasNode Node, int Index)> Nodes { get; } = [];

    /// <summary>The valid edges, by kind.</summary>
    public List<CanvasEdge> Success { get; } = [];

    public List<CanvasEdge> Reject { get; } = [];

    public List<CanvasEdge> Veto { get; } = [];

    /// <summary>Each flow node's compilation, by node id.</summary>
    public Dictionary<string, FlowCompilation> Flows { get; } = new(StringComparer.Ordinal);

    /// <summary>The start node, when there is exactly one.</summary>
    public CanvasNode? Start { get; private set; }

    public CanvasNode? Find(string id) => Nodes.Select(n => n.Node).FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));

    public UserPackArtifactTemplate? Template(string key) => _templates.GetValueOrDefault(key);

    // ---- nodes ----

    private void CheckNode(CanvasNode node, int index)
    {
        var at = new At(this, $"nodes[{index}]", node.Id, null);
        if (!NodeId().IsMatch(node.Id))
        {
            at.Add(DefinitionErrorCodes.Parse, ".id", $"'{node.Id}' isn't a node id: lower-case letters, digits and _, starting with a letter, 2-40 characters.");
        }

        if (Find(node.Id) is not null)
        {
            at.Add(DefinitionErrorCodes.DuplicateId, ".id", $"Another node is already '{node.Id}'.");
            return;
        }

        Nodes.Add((node, index));
        var data = node.Data;
        switch (node.Type)
        {
            case CanvasNodeType.Agent:
                if (data.Agent is null)
                {
                    at.Add(DefinitionErrorCodes.Parse, ".data.agent", "Choose the agent this node runs.");
                }
                else
                {
                    Agent(at, data.Agent, ".data.agent");
                }

                Checks(at, data.Validators, ".data.validators");
                Checks(at, data.Veto, ".data.veto");
                Checks(at, data.Requires, ".data.requires");
                Artefacts(at, data);
                break;
            case CanvasNodeType.Compute or CanvasNodeType.Fetch or CanvasNodeType.Render:
                RuleNode(at, node);
                NoPlaceFor(at, node);
                Checks(at, data.Requires, ".data.requires");
                Artefacts(at, data);
                break;
            case CanvasNodeType.Gate:
                NoPlaceFor(at, node);
                if (data.GateType is null)
                {
                    at.Add(DefinitionErrorCodes.Parse, ".data.gateType", "Name the gate's type (for example post_approval).");
                }

                if (data.Modes.Count == 0)
                {
                    at.Add(DefinitionErrorCodes.Parse, ".data.modes", "Choose the approval modes in which the gate asks for approval.");
                }

                Artefact(at, data.Approves, ".data.approves");
                break;
            case CanvasNodeType.Flow:
                NoPlaceFor(at, node);
                Artefacts(at, data);
                Flow(at, node);
                break;
            default:
                NoPlaceFor(at, node);
                End(at, node);
                break;
        }
    }

    private void Agent(At at, string key, string field)
    {
        if (!_agents.Contains(key))
        {
            at.Add(DefinitionErrorCodes.UserPackReference, field, $"'{key}' isn't one of this pack's agents.");
        }
    }

    private void Artefacts(At at, CanvasNodeData data)
    {
        for (var k = 0; k < data.Inputs.Count; k++)
        {
            Artefact(at, data.Inputs[k], $".data.inputs[{k}]");
        }

        Artefact(at, data.Output, ".data.output");
        Artefact(at, data.BranchOutput, ".data.branchOutput");
        foreach (var (branch, key) in data.BranchOutputs)
        {
            Artefact(at, key, $".data.branchOutputs.{branch}");
        }
    }

    private void Artefact(At at, string? key, string field)
    {
        if (key is not null && !_templates.ContainsKey(key))
        {
            at.Add(DefinitionErrorCodes.UserPackReference, field, $"'{key}' isn't one of this pack's artefact templates.");
        }
    }

    private void Flow(At at, CanvasNode node)
    {
        var data = node.Data;
        if (data.Flow is null)
        {
            at.Add(DefinitionErrorCodes.Parse, ".data.flow", "Choose the flow this node runs.");
            return;
        }

        if (_content.Flows.FirstOrDefault(f => string.Equals(f.Key, data.Flow, StringComparison.Ordinal)) is not { } flow)
        {
            at.Add(DefinitionErrorCodes.UserPackReference, ".data.flow", $"'{data.Flow}' isn't one of this pack's flows.");
            return;
        }

        var context = new FlowStageContext(node.Id, data.Inputs, data.Output)
        {
            Title = data.Title,
            BranchOutput = data.BranchOutput,
            BranchOutputs = data.BranchOutputs,
        };
        var compiled = FlowCompiler.Compile(flow, context, _content.Agents);
        foreach (var error in compiled.Errors)
        {
            // flow.config… is the flow's own settings (fixed on the Flows page); flow.<field> is this node's.
            var field = error.Path.StartsWith("flow.config", StringComparison.Ordinal) ? ".data.flow" : ".data." + error.Path["flow.".Length..];
            at.Add(CanvasCodes.Flow, field, error.Message);
        }

        if (compiled.IsValid)
        {
            Flows[node.Id] = compiled;
        }
    }

    private void End(At at, CanvasNode node)
    {
        if (node.Data.Status is not { } status || status is not (GenericRunStatus.Completed or GenericRunStatus.Failed))
        {
            at.Add(DefinitionErrorCodes.Parse, ".data.status", "An end is completed or failed.");
            return;
        }

        var first = Nodes.Select(n => n.Node).FirstOrDefault(n => n.Type == CanvasNodeType.End && n.Data.Status == status && !ReferenceEquals(n, node));
        if (first is not null)
        {
            at.Add(DefinitionErrorCodes.Parse, ".data.status", $"A pipeline has one {status.ToWire()} end; connect to '{first.Id}' instead.");
        }
    }

    // ---- edges ----

    private void CheckEdge(CanvasEdge edge, string path)
    {
        var at = new At(this, path, null, edge.Id);
        if (Success.Concat(Reject).Concat(Veto).Any(e => string.Equals(e.Id, edge.Id, StringComparison.Ordinal)))
        {
            at.Add(DefinitionErrorCodes.DuplicateId, ".id", $"Another edge is already '{edge.Id}'.");
            return;
        }

        var source = Find(edge.Source);
        var target = Find(edge.Target);
        string? problem = (source, target) switch
        {
            (null, _) => $"The edge starts at '{edge.Source}', which isn't a node.",
            (_, null) => $"The edge ends at '{edge.Target}', which isn't a node.",
            ({ Type: CanvasNodeType.End }, _) => $"'{edge.Source}' is an end; an end has no outgoing edges.",
            _ => null,
        };
        if (problem is null && edge.Kind == CanvasEdgeKind.Success && edge.Source == edge.Target)
        {
            at.Add(CanvasCodes.Cycle, string.Empty, $"'{edge.Source}' connects to itself; loops go through reject or veto edges.");
            return;
        }

        if (problem is null)
        {
            problem = edge.Kind switch
            {
                CanvasEdgeKind.Success => SuccessProblem(edge, target!),
                CanvasEdgeKind.Reject => source!.Type != CanvasNodeType.Gate
                    ? "A reject edge starts at a gate."
                    : Reject.Any(e => e.Source == edge.Source) ? $"'{edge.Source}' already has a reject edge." : null,
                _ => VetoProblem(edge, source!, target!),
            };
        }

        if (problem is not null)
        {
            at.Add(CanvasCodes.Edge, string.Empty, problem);
            return;
        }

        (edge.Kind switch { CanvasEdgeKind.Success => Success, CanvasEdgeKind.Reject => Reject, _ => Veto }).Add(edge);
    }

    private string? SuccessProblem(CanvasEdge edge, CanvasNode target)
    {
        if (target is { Type: CanvasNodeType.End, Data.Status: GenericRunStatus.Failed })
        {
            return "A run reaches the failed end only when an agent's onInvalid is fail, not along a success edge.";
        }

        return Success.Any(e => e.Source == edge.Source)
            ? $"'{edge.Source}' already has a success edge; a stage goes on to one next stage."
            : null;
    }

    private string? VetoProblem(CanvasEdge edge, CanvasNode source, CanvasNode target)
    {
        if (source.Type != CanvasNodeType.Agent || source.Data.Veto.Count == 0)
        {
            return "A veto edge starts at an agent node with veto agents.";
        }

        if (target is { Type: CanvasNodeType.End, Data.Status: GenericRunStatus.Failed })
        {
            return "A veto completes the run (outcome vetoed); connect it to an earlier node or the completed end.";
        }

        return Veto.Any(e => e.Source == edge.Source) ? $"'{edge.Source}' already has a veto edge." : null;
    }

    // ---- structure ----

    private void CheckStructure()
    {
        var stages = Nodes.Where(n => n.Node.Type != CanvasNodeType.End).ToList();
        if (stages.Count == 0)
        {
            Add(CanvasCodes.Start, "nodes", "Add an agent, gate or flow node to start the pipeline.", null);
            return;
        }

        var starts = stages.Where(n => !Success.Any(e => e.Target == n.Node.Id)).ToList();
        if (starts.Count == 0)
        {
            Add(CanvasCodes.Start, "nodes", "Every node has an incoming success edge, so the pipeline has no start.", null);
        }
        else if (starts.Count > 1)
        {
            var names = string.Join(", ", starts.Select(s => $"'{s.Node.Id}'"));
            foreach (var (node, index) in starts)
            {
                Add(CanvasCodes.Start, $"nodes[{index}]", $"A pipeline has one start (a node with no incoming success edge); {names} all are.", node.Id);
            }
        }
        else
        {
            Start = starts[0].Node;
        }

        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (node, index) in stages.OrderBy(n => n.Node.Id, StringComparer.Ordinal))
        {
            if (reported.Contains(node.Id) || !Reaches(node.Id, node.Id))
            {
                continue;
            }

            var cycle = stages.Select(s => s.Node.Id).Where(id => Reaches(node.Id, id) && Reaches(id, node.Id)).Order(StringComparer.Ordinal).ToList();
            reported.UnionWith(cycle);
            Add(CanvasCodes.Cycle, $"nodes[{index}]", $"Success edges go round {string.Join(" → ", cycle)}; loops go through reject or veto edges.", node.Id);
        }

        foreach (var (node, index) in stages)
        {
            if (Start is not null && node != Start && !Reaches(Start.Id, node.Id))
            {
                Add(CanvasCodes.Unreachable, $"nodes[{index}]", $"Nothing leads to '{node.Id}' from the start ('{Start.Id}').", node.Id);
            }

            if (!Success.Any(e => e.Source == node.Id))
            {
                Add(CanvasCodes.DeadEnd, $"nodes[{index}]", $"'{node.Id}' has no success edge; connect it to the next node or an end.", node.Id);
            }

            CheckInputs(node, index);
        }

        CheckBackEdges();
    }

    private void CheckBackEdges()
    {
        foreach (var edge in Reject.Concat(Veto).ToList())
        {
            var target = Find(edge.Target)!;
            var toEnd = edge.Kind == CanvasEdgeKind.Veto && target.Type == CanvasNodeType.End;
            if (!toEnd && (target.Type == CanvasNodeType.End || !Reaches(edge.Target, edge.Source)))
            {
                var path = $"edges[{IndexOfEdge(edge)}]";
                var message = $"A {edge.Kind.ToWire()} edge goes back to a node before '{edge.Source}'; '{edge.Target}' isn't one.";
                Diagnostics.Add(new CanvasDiagnostic(CanvasCodes.Edge, path, message) { EdgeId = edge.Id });
                Reject.Remove(edge);
                Veto.Remove(edge);
            }
        }
    }

    private void CheckInputs(CanvasNode node, int index)
    {
        var inputs = InputsOf(node);
        for (var k = 0; k < inputs.Count; k++)
        {
            var key = inputs[k];
            if (Template(key) is not { } template || template.Input || template.Scope == ArtifactScope.Project)
            {
                continue;
            }

            var produced = Nodes.Any(n => n.Node != node && Produces(n.Node, key) && Reaches(n.Node.Id, node.Id));
            if (!produced)
            {
                // FR-515, FR-516: a compute or fetch node with no inputs of its own reads the artefacts its rule declares.
                var field = node.Data.Inputs.Count > 0 ? $"data.inputs[{k}]" : "data.rule";
                Add(CanvasCodes.Input, $"nodes[{index}].{field}",
                    $"No node before '{node.Id}' produces '{key}', and it isn't an input (input: true) or a project artefact.", node.Id);
            }
        }
    }

    private static bool Produces(CanvasNode node, string key) =>
        string.Equals(node.Data.Output, key, StringComparison.Ordinal)
        || string.Equals(node.Data.BranchOutput, key, StringComparison.Ordinal)
        || node.Data.BranchOutputs.Values.Contains(key, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="to"/> is reachable from <paramref name="from"/> along one or more success edges.</summary>
    public bool Reaches(string from, string to)
    {
        if (!_reach.TryGetValue(from, out var reached))
        {
            reached = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>([from]);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var next in Success.Where(e => e.Source == current).Select(e => e.Target).ToList())
                {
                    if (reached.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            _reach[from] = reached;
        }

        return reached.Contains(to);
    }

    private int IndexOfEdge(CanvasEdge edge) => _edgeIndex.GetValueOrDefault(edge.Id);

    private void Add(string code, string path, string message, string? nodeId) =>
        Diagnostics.Add(new CanvasDiagnostic(code, path, message) { NodeId = nodeId });

    [GeneratedRegex(@"^[a-z][a-z0-9_]{1,39}\z", RegexOptions.CultureInvariant)]
    private static partial Regex NodeId();

    /// <summary>Adds diagnostics about one node or edge at a path under it.</summary>
    private readonly struct At(CanvasAnalysis analysis, string path, string? nodeId, string? edgeId)
    {
        public void Add(string code, string field, string message) =>
            analysis.Diagnostics.Add(new CanvasDiagnostic(code, path + field, message) { NodeId = nodeId, EdgeId = edgeId });
    }
}
