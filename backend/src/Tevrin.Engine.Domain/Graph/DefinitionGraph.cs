using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Graph;

/// <summary>
/// FR-449, §4.106: a pipeline definition as a flow chart, for display (the run graph, FR-450) and as the inverse of the
/// canvas compiler. Pure and deterministic: the same definition always gives the same nodes, edges and groups in the
/// same order.
/// <list type="bullet">
/// <item><b>Nodes.</b> One per stage (top level and parallel branch stages), with the stage id as the node id, in
/// definition order (a group's members right after it, branch by branch); then the ends. A gate is an attribute of the
/// stage it guards (<see cref="GraphNode.Gate"/>), because a gate is a stage's <i>entry</i> gate (§4.53) with no id of its
/// own: a stage that is only an approval draws as a <see cref="GraphNodeKind.Gate"/> node, as the canvas's <c>gate</c>
/// node does.</item>
/// <item><b>Groups.</b> A parallel, fan-out, variants, map or conversation stage is a group node holding its members.
/// Flow enters the group node, goes to each branch's head and leaves from each branch's tail (a conversation's
/// participants take turns, so its flow leaves from the group node).</item>
/// <item><b>Ends.</b> The completed end (the definition's completed status) always exists: the main flow's last stage
/// goes there, <c>on_veto: { end: vetoed }</c> goes there (a vetoed run completes, FR-344), and follow-ups leave from it.
/// The failed end exists only when an <c>on_invalid: { then: fail }</c> goes there.</item>
/// <item><b>Edges</b> are sorted by source node, then <see cref="GraphEdgeKind"/>, then target node; each id occurs once
/// and both ends are nodes of the graph.</item>
/// </list>
/// </summary>
public sealed record DefinitionGraph(IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphEdge> Edges, IReadOnlyList<GraphGroup> Groups)
{
    /// <summary>The graph of <paramref name="definition"/> (a loaded, validated definition; edges whose target isn't a
    /// stage of it are left out).</summary>
    public static DefinitionGraph From(PipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new DefinitionGraphBuilder(definition).Build();
    }

    /// <summary>Node <paramref name="id"/>, or <c>null</c>.</summary>
    public GraphNode? FindNode(string? id) => Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));

    /// <summary>Group <paramref name="id"/>, or <c>null</c>.</summary>
    public GraphGroup? FindGroup(string? id) => Groups.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.Ordinal));

    /// <summary>The edges leaving <paramref name="nodeId"/>, in order.</summary>
    public IEnumerable<GraphEdge> EdgesFrom(string nodeId) => Edges.Where(e => string.Equals(e.Source, nodeId, StringComparison.Ordinal));

    /// <summary>The edges entering <paramref name="nodeId"/>, in order.</summary>
    public IEnumerable<GraphEdge> EdgesTo(string nodeId) => Edges.Where(e => string.Equals(e.Target, nodeId, StringComparison.Ordinal));
}
