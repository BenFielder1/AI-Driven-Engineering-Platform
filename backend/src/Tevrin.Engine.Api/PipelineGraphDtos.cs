using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-449 (§4.106): a definition as a flow chart: its nodes (stages, gate-only stages, groups and their members, ends),
/// edges and groups, in the order <see cref="DefinitionGraph.From"/> gives them. Per-run state (stage status, iteration
/// count, pending gate) comes from the run and stage endpoints (FR-450), not from here.
/// </summary>
public sealed record DefinitionGraphDto(
    IReadOnlyList<DefinitionGraphNodeDto> Nodes,
    IReadOnlyList<DefinitionGraphEdgeDto> Edges,
    IReadOnlyList<DefinitionGraphGroupDto> Groups);

/// <summary>
/// FR-449: one node. <c>id</c> is the stage id, <c>&lt;stage&gt;/&lt;branch&gt;</c> for a member the definition doesn't name
/// as a stage, or an end's status name. <c>stageId</c> is the stage whose executions the node shows (<c>null</c> for an
/// end); <c>groupId</c> and <c>branch</c> place a member in its group; <c>status</c> is the pack status while the run is
/// in the stage (for an end, the status the run ends with) and <c>endStatus</c> an end's generic status.
/// </summary>
public sealed record DefinitionGraphNodeDto(string Id, GraphNodeKind Kind, string Title)
{
    public string? StageId { get; init; }

    public string? GroupId { get; init; }

    public string? Branch { get; init; }

    public string? Status { get; init; }

    public GenericRunStatus? EndStatus { get; init; }

    /// <summary>Whether the stage is one of the definition's <c>start</c> stages.</summary>
    public bool IsStart { get; init; }

    /// <summary>Whether the stage is a follow-up stage (FR-354), run after the run completes.</summary>
    public bool IsFollowUp { get; init; }

    public string? Agent { get; init; }

    public string? Handler { get; init; }

    /// <summary>The stage's entry gate (§4.53), or <c>null</c>.</summary>
    public PipelineStageGateDto? Gate { get; init; }
}

/// <summary>
/// FR-449: one edge, <c>id</c> = <c>&lt;source&gt;-&gt;&lt;target&gt;:&lt;kind&gt;</c>. <c>label</c> is a loop's title,
/// <c>vetoed</c>, <c>fail</c> or a follow-up's schedule; <c>maxIterations</c> a reject or loop edge's fixed cap, or
/// <c>maxIterationsSetting</c> the project setting that holds it.
/// </summary>
public sealed record DefinitionGraphEdgeDto(string Id, string Source, string Target, GraphEdgeKind Kind)
{
    public string? Label { get; init; }

    public int? MaxIterations { get; init; }

    public string? MaxIterationsSetting { get; init; }
}

/// <summary>FR-449: a group (the group node's id) and its branches; <c>selection</c> is a variants stage's selection
/// (<c>gate</c> or the selecting agent's key), <c>null</c> otherwise.</summary>
public sealed record DefinitionGraphGroupDto(string Id, GraphGroupKind Kind, IReadOnlyList<DefinitionGraphBranchDto> Branches)
{
    public string? Selection { get; init; }
}

/// <summary>FR-449: one branch of a group: its id (as the members' <c>branch</c>), label and node ids in order.</summary>
public sealed record DefinitionGraphBranchDto(string Id, string Label, IReadOnlyList<string> NodeIds);

/// <summary>FR-449: the pure mapping from <see cref="DefinitionGraph"/> to its DTO (the stage definitions stay inside).</summary>
public static class DefinitionGraphDtoMapper
{
    public static DefinitionGraphDto ToDto(DefinitionGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        return new DefinitionGraphDto(
            [.. graph.Nodes.Select(ToDto)],
            [.. graph.Edges.Select(ToDto)],
            [.. graph.Groups.Select(ToDto)]);
    }

    private static DefinitionGraphNodeDto ToDto(GraphNode node) => new(node.Id, node.Kind, node.Title)
    {
        StageId = node.StageId,
        GroupId = node.Group,
        Branch = node.Branch,
        Status = node.Status,
        EndStatus = node.EndStatus,
        IsStart = node.Start,
        IsFollowUp = node.FollowUp,
        Agent = node.Agent,
        Handler = node.Handler,
        Gate = node.Gate is { } gate ? new PipelineStageGateDto(gate.Type, gate.Modes, gate.Approves) { Description = gate.Description } : null,
    };

    private static DefinitionGraphEdgeDto ToDto(GraphEdge edge) => new(edge.Id, edge.Source, edge.Target, edge.Kind)
    {
        Label = edge.Label,
        MaxIterations = edge.MaxIterations?.Value,
        MaxIterationsSetting = edge.MaxIterations?.Setting,
    };

    private static DefinitionGraphGroupDto ToDto(GraphGroup group) =>
        new(group.Id, group.Kind, [.. group.Branches.Select(b => new DefinitionGraphBranchDto(b.Id, b.Label, [.. b.NodeIds]))])
        {
            Selection = group.Select,
        };
}
