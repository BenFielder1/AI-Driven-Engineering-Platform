using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Graph;

/// <summary>
/// FR-449: what a <see cref="GraphNode"/> draws. A stage's kind is its work (<see cref="Agent"/>, <see cref="Handler"/>,
/// <see cref="Manual"/>) or, for a stage that is only an approval, <see cref="Gate"/>; a stage that holds members is its
/// group's kind (<see cref="Parallel"/>, <see cref="FanOut"/>, <see cref="Variants"/>, <see cref="Map"/>,
/// <see cref="Conversation"/>). <see cref="End"/> is where a run finishes (a completed or failed status).
/// </summary>
public enum GraphNodeKind
{
    Agent = 0,
    Handler = 1,
    Manual = 2,
    Gate = 3,
    Parallel = 4,
    FanOut = 5,
    Variants = 6,
    Map = 7,
    Conversation = 8,
    End = 9,
}

/// <summary>FR-449: the constructs a group stands for.</summary>
public enum GraphGroupKind
{
    Parallel = 0,
    FanOut = 1,
    Variants = 2,
    Map = 3,
    Conversation = 4,
}

/// <summary>
/// FR-449: why a run moves along an edge. <see cref="Success"/> is the forward flow (<c>on_success</c> or the next stage);
/// <see cref="Reject"/> a gate's <c>on_reject</c>; <see cref="Veto"/> an <c>on_veto</c> (to an earlier stage, or to the
/// completed end for <c>end: vetoed</c>); <see cref="Route"/> an agent's <c>routes</c> or a stage's <c>loop</c>;
/// <see cref="Invalid"/> an <c>on_invalid</c> that fails the run; <see cref="FollowUp"/> a follow-up queued once the run
/// completes. The order is the edge sort order.
/// </summary>
public enum GraphEdgeKind
{
    Success = 0,
    Reject = 1,
    Veto = 2,
    Route = 3,
    Invalid = 4,
    FollowUp = 5,
}

/// <summary>FR-449, FR-450: a stage's entry gate (§4.53): what is approved to enter it, and in which approval modes.</summary>
public sealed record GraphGate(string Type, IReadOnlyList<ApprovalMode> Modes, string? Approves, string? Description);

/// <summary>
/// FR-449: one node. A stage's node has the stage id as its <see cref="Id"/>; a member the definition doesn't name as a
/// stage (a fan-out or variant branch, a map's items and reduce, a conversation participant) has
/// <c>&lt;stage&gt;/&lt;branch&gt;</c>, and an end has its status name (prefixed <c>end_</c> if a stage already has that id).
/// </summary>
public sealed record GraphNode(string Id, GraphNodeKind Kind, string Title)
{
    /// <summary>The stage whose executions this node shows (for a member, its owning stage); <c>null</c> for an end.</summary>
    public string? StageId { get; init; }

    /// <summary>The group node this node is a member of, or <c>null</c> at the top level.</summary>
    public string? Group { get; init; }

    /// <summary>The member's branch in <see cref="Group"/>: a parallel branch id (<c>0</c>, <c>1</c>…), a fan-out or variant
    /// label (<c>StageExecution.Branch</c>), <c>items</c> for a map, or a conversation role.</summary>
    public string? Branch { get; init; }

    /// <summary>The pack status while the run is in the stage; for an end, the status the run ends with.</summary>
    public string? Status { get; init; }

    /// <summary>For an end: <see cref="GenericRunStatus.Completed"/> or <see cref="GenericRunStatus.Failed"/>.</summary>
    public GenericRunStatus? EndStatus { get; init; }

    /// <summary>Whether the stage is one of the definition's <c>start</c> stages.</summary>
    public bool Start { get; init; }

    /// <summary>Whether the stage is a follow-up stage (FR-354): outside the main flow, run after the run completes.</summary>
    public bool FollowUp { get; init; }

    /// <summary>The agent key the node runs (the stage's agent, or the branch's), or <c>null</c>.</summary>
    public string? Agent { get; init; }

    /// <summary>The stage handler the node runs, or <c>null</c>.</summary>
    public string? Handler { get; init; }

    /// <summary>The stage's entry gate, or <c>null</c>.</summary>
    public GraphGate? Gate { get; init; }

    /// <summary>The stage definition when <see cref="Id"/> is a stage id (for the canvas compiler and the endpoint);
    /// <c>null</c> for members and ends.</summary>
    public StageDefinition? Stage { get; init; }
}

/// <summary>
/// FR-449: one edge. <see cref="Id"/> is <c>&lt;source&gt;-&gt;&lt;target&gt;:&lt;kind&gt;</c> (the kind's wire name), unique in
/// a graph.
/// </summary>
public sealed record GraphEdge(string Source, string Target, GraphEdgeKind Kind)
{
    public string Id => $"{Source}->{Target}:{Kind.ToWire()}";

    /// <summary>A short qualifier: a loop's title, <c>vetoed</c> for <c>end: vetoed</c>, <c>fail</c> for an
    /// <c>on_invalid</c>, a follow-up's schedule (<c>every 1d for 400d</c>, <c>after 1d, 5d</c>); <c>null</c> otherwise.</summary>
    public string? Label { get; init; }

    /// <summary>The cap on a reject or loop edge (<c>max_iterations</c>), or <c>null</c>.</summary>
    public IterationCap? MaxIterations { get; init; }
}

/// <summary>FR-449: one branch of a group: its id (as <see cref="GraphNode.Branch"/>), a label, and its nodes in order.</summary>
public sealed record GraphBranch(string Id, string Label, IReadOnlyList<string> NodeIds);

/// <summary>
/// FR-449: a group, drawn as a box around its members. <see cref="Id"/> is the group node's id (the stage id).
/// <see cref="Select"/> is a variants stage's selection: <c>gate</c> or the selecting agent's key.
/// </summary>
public sealed record GraphGroup(string Id, GraphGroupKind Kind, IReadOnlyList<GraphBranch> Branches)
{
    public string? Select { get; init; }

    /// <summary>Every member node id, branch by branch.</summary>
    public IEnumerable<string> Members => Branches.SelectMany(b => b.NodeIds);
}
