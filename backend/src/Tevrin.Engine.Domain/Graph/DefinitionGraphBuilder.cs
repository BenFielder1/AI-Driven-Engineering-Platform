using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Graph;

/// <summary>FR-449: builds a <see cref="DefinitionGraph"/> (see there for the rules). One instance per call.</summary>
internal sealed class DefinitionGraphBuilder
{
    /// <summary>The separator between a stage id and a member's branch in a member node id.</summary>
    public const char MemberSeparator = '/';

    private const string EndPrefix = "end_";
    private const string MapItemsBranch = "items";
    private const string ReduceMember = "reduce";

    private readonly PipelineDefinition _definition;
    private readonly List<GraphNode> _nodes = [];
    private readonly List<GraphEdge> _edges = [];
    private readonly List<GraphGroup> _groups = [];
    private readonly HashSet<string> _stageIds;
    private readonly string _completedStatus;
    private readonly string _completedEnd;
    private readonly string _failedStatus;
    private readonly string _failedEnd;
    private bool _failedEndUsed;

    public DefinitionGraphBuilder(PipelineDefinition definition)
    {
        _definition = definition;
        _stageIds = definition.AllStages.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        _completedStatus = RunDriverRules.CompletedStatus(definition);
        _failedStatus = definition.Statuses.FirstOrDefault(s => s.Generic == GenericRunStatus.Failed)?.Name
            ?? GenericRunStatus.Failed.ToWire();
        _completedEnd = EndId(_completedStatus, null);
        _failedEnd = EndId(_failedStatus, _completedEnd);
    }

    public DefinitionGraph Build()
    {
        foreach (var stage in _definition.Stages)
        {
            AddStage(stage, group: null, branch: null);
        }

        foreach (var stage in _definition.Stages)
        {
            var successor = FollowUpRules.IsFollowUpStage(_definition, stage.Id)
                ? null
                : _definition.SuccessorOf(stage.Id) ?? _completedEnd;
            Wire(stage, successor);
        }

        foreach (var followUp in _definition.FollowUps)
        {
            Edge(_completedEnd, followUp.Stage, GraphEdgeKind.FollowUp, FollowUpLabel(followUp));
        }

        _nodes.Add(new GraphNode(_completedEnd, GraphNodeKind.End, Words(_completedStatus))
        {
            Status = _completedStatus,
            EndStatus = GenericRunStatus.Completed,
        });
        if (_failedEndUsed)
        {
            _nodes.Add(new GraphNode(_failedEnd, GraphNodeKind.End, Words(_failedStatus))
            {
                Status = _failedStatus,
                EndStatus = GenericRunStatus.Failed,
            });
        }

        return new DefinitionGraph([.. _nodes], SortedEdges(), [.. _groups]);
    }

    /// <summary>The node of <paramref name="stage"/>, then its members (a group's, branch by branch, recursively).</summary>
    private void AddStage(StageDefinition stage, string? group, string? branch)
    {
        _nodes.Add(new GraphNode(stage.Id, KindOf(stage), Words(stage.Title, stage.Id))
        {
            StageId = stage.Id,
            Group = group,
            Branch = branch,
            Status = stage.Status,
            Start = _definition.Start.Contains(stage.Id, StringComparer.Ordinal),
            FollowUp = FollowUpRules.IsFollowUpStage(_definition, stage.Id),
            Agent = stage.Agent?.Key,
            Handler = stage.Handler,
            Gate = stage.Gate is { } gate ? new GraphGate(gate.Type, gate.Modes, gate.Approves, gate.Description) : null,
            Stage = stage,
        });

        if (stage.Parallel is { } parallel)
        {
            var branches = new List<GraphBranch>();
            for (var i = 0; i < parallel.Branches.Count; i++)
            {
                var branchId = RunDriverRules.BranchId(i);
                var stages = parallel.Branches[i];
                foreach (var member in stages)
                {
                    AddStage(member, stage.Id, branchId);
                }

                var label = stages.Count > 0 ? Words(stages[0].Title, stages[0].Id) : branchId;
                branches.Add(new GraphBranch(branchId, label, [.. stages.Select(s => s.Id)]));
            }

            _groups.Add(new GraphGroup(stage.Id, GraphGroupKind.Parallel, branches));
        }
        else if (stage.Map is { } map)
        {
            var items = Member(stage, MapItemsBranch, $"Each item of {map.Over}", map.Agent, map.Handler, MapItemsBranch);
            List<string> nodeIds = [items];
            if (stage.Reduce is { } reduce)
            {
                nodeIds.Add(Member(stage, ReduceMember, "Reduce", reduce.Agent, reduce.Handler, MapItemsBranch));
            }

            _groups.Add(new GraphGroup(stage.Id, GraphGroupKind.Map, [new GraphBranch(MapItemsBranch, $"Each item of {map.Over}", nodeIds)]));
        }
        else if (stage.Conversation is { } conversation)
        {
            var branches = conversation.Participants
                .Select(p => new GraphBranch(p.Role, Words(p.Role), [Member(stage, p.Role, Words(p.Role), p.Agent, null, p.Role)]))
                .ToList();
            _groups.Add(new GraphGroup(stage.Id, GraphGroupKind.Conversation, branches));
        }
        else if (stage.Variants is not null || stage.FanOut is not null)
        {
            var variants = stage.Variants is not null;
            var branches = FanOutRules.Branches(stage)
                .Select(b =>
                {
                    var title = variants ? $"Variant {b.Label}" : b.AgentKey is { } key ? Words(key) : $"Sample {b.Label}";
                    return new GraphBranch(b.Label, title, [Member(stage, b.Label, title, b.AgentKey ?? stage.Agent?.Key, null, b.Label)]);
                })
                .ToList();
            _groups.Add(new GraphGroup(stage.Id, variants ? GraphGroupKind.Variants : GraphGroupKind.FanOut, branches)
            {
                Select = stage.Variants is { } v ? v.SelectAgent ?? "gate" : null,
            });
        }
    }

    /// <summary>Adds a member node of group <paramref name="stage"/> and returns its id.</summary>
    private string Member(StageDefinition stage, string name, string title, string? agent, string? handler, string branch)
    {
        var id = stage.Id + MemberSeparator + name;
        _nodes.Add(new GraphNode(id, handler is not null ? GraphNodeKind.Handler : GraphNodeKind.Agent, title)
        {
            StageId = stage.Id,
            Group = stage.Id,
            Branch = branch,
            Status = stage.Status,
            FollowUp = FollowUpRules.IsFollowUpStage(_definition, stage.Id),
            Agent = handler is null ? agent : null,
            Handler = handler,
        });
        return id;
    }

    /// <summary>The flow out of <paramref name="stage"/> (and into and through its members) to <paramref name="successor"/>
    /// (<c>null</c>: none, for a follow-up stage), then its backward and failure edges.</summary>
    private void Wire(StageDefinition stage, string? successor)
    {
        var group = _groups.FirstOrDefault(g => string.Equals(g.Id, stage.Id, StringComparison.Ordinal));
        if (stage.Parallel is { } parallel)
        {
            foreach (var branch in parallel.Branches.Where(b => b.Count > 0))
            {
                Edge(stage.Id, branch[0].Id, GraphEdgeKind.Success);
                for (var j = 0; j < branch.Count; j++)
                {
                    Wire(branch[j], j + 1 < branch.Count ? branch[j + 1].Id : successor);
                }
            }
        }
        else if (group is not null && group.Kind != GraphGroupKind.Conversation)
        {
            foreach (var branch in group.Branches)
            {
                Edge(stage.Id, branch.NodeIds[0], GraphEdgeKind.Success);
                for (var j = 1; j < branch.NodeIds.Count; j++)
                {
                    Edge(branch.NodeIds[j - 1], branch.NodeIds[j], GraphEdgeKind.Success);
                }

                if (successor is not null)
                {
                    Edge(branch.NodeIds[^1], successor, GraphEdgeKind.Success);
                }
            }
        }
        else if (successor is not null)
        {
            Edge(stage.Id, successor, GraphEdgeKind.Success);
        }

        BackEdges(stage);
    }

    /// <summary>A stage's reject, veto, route, loop and invalid edges.</summary>
    private void BackEdges(StageDefinition stage)
    {
        if (stage.OnReject is { } reject)
        {
            Edge(stage.Id, reject.To, GraphEdgeKind.Reject, maxIterations: reject.MaxIterations);
        }

        if (stage.OnVeto is { To: { } vetoTo })
        {
            Edge(stage.Id, vetoTo, GraphEdgeKind.Veto);
        }
        else if (stage.OnVeto is not null || stage.Veto.Count > 0)
        {
            // FR-344: end: vetoed (or no on_veto) completes the run with outcome vetoed.
            Edge(stage.Id, _completedEnd, GraphEdgeKind.Veto, OnVetoDefinition.Vetoed);
        }

        if (stage.Loop is { } loop)
        {
            Edge(stage.Id, loop.To, GraphEdgeKind.Route, loop.EffectiveTitle, loop.MaxIterations);
        }

        foreach (var route in stage.Routes)
        {
            Edge(stage.Id, route, GraphEdgeKind.Route);
        }

        if (stage.OnInvalid is { Then: InvalidOutcome.Fail })
        {
            _failedEndUsed = true;
            Edge(stage.Id, _failedEnd, GraphEdgeKind.Invalid, InvalidOutcome.Fail.ToWire());
        }
    }

    private void Edge(string source, string target, GraphEdgeKind kind, string? label = null, IterationCap? maxIterations = null) =>
        _edges.Add(new GraphEdge(source, target, kind) { Label = label, MaxIterations = maxIterations });

    /// <summary>The edges whose ends are both nodes, first of each id kept, sorted by source node, kind, then target node.</summary>
    private List<GraphEdge> SortedEdges()
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _nodes.Count; i++)
        {
            index.TryAdd(_nodes[i].Id, i);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        return
        [
            .. _edges
                .Where(e => index.ContainsKey(e.Source) && index.ContainsKey(e.Target) && seen.Add(e.Id))
                .OrderBy(e => index[e.Source])
                .ThenBy(e => e.Kind)
                .ThenBy(e => index[e.Target]),
        ];
    }

    /// <summary>An end node's id: its status name, prefixed when a stage (or <paramref name="taken"/>) already has it.</summary>
    private string EndId(string status, string? taken)
    {
        var id = status;
        while (_stageIds.Contains(id) || string.Equals(id, taken, StringComparison.Ordinal))
        {
            id = EndPrefix + id;
        }

        return id;
    }

    private static GraphNodeKind KindOf(StageDefinition stage) => stage switch
    {
        { Parallel: not null } => GraphNodeKind.Parallel,
        { Map: not null } => GraphNodeKind.Map,
        { Conversation: not null } => GraphNodeKind.Conversation,
        { Variants: not null } => GraphNodeKind.Variants,
        { FanOut: not null } => GraphNodeKind.FanOut,
        { Kind: StageKind.Agent } => GraphNodeKind.Agent,
        { Kind: StageKind.Code } => GraphNodeKind.Handler,
        { Gate: not null, Handlers.Count: 0, Agents.Count: 0 } => GraphNodeKind.Gate,
        _ => GraphNodeKind.Manual,
    };

    private static string FollowUpLabel(FollowUpDefinition followUp) =>
        followUp.Repeats
            ? followUp.For is { } span ? $"every {followUp.Every} for {span}" : $"every {followUp.Every}"
            : $"after {string.Join(", ", followUp.After)}";

    private static string Words(string? title, string fallback) =>
        string.IsNullOrWhiteSpace(title) ? KeyWords.Humanise(fallback) : title;

    private static string Words(string key) => KeyWords.Humanise(key);
}
