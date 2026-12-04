using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>FR-459, §4.106: what a canvas node is. Each compiles to a stage (an <c>end</c> to a final status).</summary>
public enum CanvasNodeType
{
    Agent = 0,
    Gate = 1,
    Flow = 2,
    End = 3,
}

/// <summary>FR-459, §4.106: why a run moves along a canvas edge. <see cref="Success"/> is the forward flow;
/// <see cref="Reject"/> goes from a gate back to an earlier node; <see cref="Veto"/> from an agent with veto agents back to
/// an earlier node or to the completed end.</summary>
public enum CanvasEdgeKind
{
    Success = 0,
    Reject = 1,
    Veto = 2,
}

/// <summary>A node's place on the canvas. Positions aren't behaviour (§4.104): they only break ties in stage order.</summary>
public sealed record CanvasPosition(double X, double Y);

/// <summary>FR-461: an agent node's <c>onInvalid</c>: retry with the validators' feedback up to <see cref="Retry"/>
/// attempts, then <see cref="Then"/>.</summary>
public sealed record CanvasOnInvalid(int Retry, InvalidOutcome Then);

/// <summary>
/// FR-459, FR-461, §4.106: a node's settings. Which fields apply depends on the node's type:
/// <list type="bullet">
/// <item><c>agent</c>: <see cref="Agent"/>, <see cref="Inputs"/>, <see cref="Output"/>, <see cref="Validators"/>,
/// <see cref="OnInvalid"/>, <see cref="Veto"/>, <see cref="ToolPolicy"/>.</item>
/// <item><c>gate</c>: <see cref="GateType"/>, <see cref="Approves"/>, <see cref="Modes"/>, <see cref="Description"/>.</item>
/// <item><c>flow</c>: <see cref="Flow"/>, <see cref="Inputs"/>, <see cref="Output"/>, and <see cref="BranchOutput"/> (an
/// <c>ensemble</c>) or <see cref="BranchOutputs"/> (a <c>debate</c>).</item>
/// <item><c>end</c>: <see cref="Status"/> (<c>completed</c> or <c>failed</c>).</item>
/// </list>
/// <see cref="Title"/> is the stage title on every type (the id in words when absent).
/// </summary>
public sealed record CanvasNodeData
{
    public string? Title { get; init; }

    public string? Agent { get; init; }

    public IReadOnlyList<string> Inputs { get; init; } = [];

    public string? Output { get; init; }

    public IReadOnlyList<string> Validators { get; init; } = [];

    public CanvasOnInvalid? OnInvalid { get; init; }

    public IReadOnlyList<string> Veto { get; init; } = [];

    public ToolTier? ToolPolicy { get; init; }

    public string? GateType { get; init; }

    public string? Approves { get; init; }

    public IReadOnlyList<ApprovalMode> Modes { get; init; } = [];

    public string? Description { get; init; }

    public string? Flow { get; init; }

    public string? BranchOutput { get; init; }

    public IReadOnlyDictionary<string, string> BranchOutputs { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public GenericRunStatus? Status { get; init; }
}

/// <summary>FR-459: one node. <see cref="Id"/> is the stage id (<c>^[a-z][a-z0-9_]{1,39}$</c>); an end's id is its status
/// name.</summary>
public sealed record CanvasNode(string Id, CanvasNodeType Type, CanvasPosition Position, CanvasNodeData Data);

/// <summary>FR-459: one edge. <see cref="MaxIterations"/> caps a <c>reject</c> edge's loop (1–100; default
/// <see cref="CanvasDocument.DefaultRejectCap"/>).</summary>
public sealed record CanvasEdge(string Id, string Source, string Target, CanvasEdgeKind Kind)
{
    public int? MaxIterations { get; init; }
}

/// <summary>
/// FR-459, §4.106 (1.0.0): a canvas pipeline as stored (<c>pack_pipelines.canvas</c>, <c>jsonb</c>):
/// <c>{ nodes: [{ id, type, position: { x, y }, data }], edges: [{ id, source, target, kind, maxIterations? }] }</c>.
/// <see cref="CanvasDocumentReader.Read"/> parses it; <see cref="CanvasCompiler"/> turns it into a definition.
/// </summary>
public sealed record CanvasDocument(IReadOnlyList<CanvasNode> Nodes, IReadOnlyList<CanvasEdge> Edges)
{
    /// <summary>The loop cap a <c>reject</c> edge gets when it names none (the engine needs one on a backward
    /// <c>on_reject</c>).</summary>
    public const int DefaultRejectCap = 3;

    public static CanvasDocument Empty { get; } = new([], []);

    /// <summary>Node <paramref name="id"/> (the first, if repeated), or <c>null</c>.</summary>
    public CanvasNode? FindNode(string? id) => Nodes.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
}

/// <summary>
/// FR-460: one problem with a pipeline: a code (<c>CANVAS_*</c>, <c>DEF_*</c>), a message, the node or edge it is about
/// when known, and a path. Canvas problems' paths point into the document (<c>nodes[1].data.agent</c>, <c>edges[0]</c>);
/// the definition validator's and the user-pack rules' point into the compiled definition (<c>stages[1].gate</c>), with the
/// node that stage came from.
/// </summary>
public sealed record CanvasDiagnostic(string Code, string Path, string Message)
{
    public string? NodeId { get; init; }

    public string? EdgeId { get; init; }

    public override string ToString() => $"{Code} at {Path}: {Message}";
}

/// <summary>FR-460, §4.106: the canvas diagnostic codes (the definition codes, <see cref="DefinitionErrorCodes"/>, are used
/// for the rest).</summary>
public static class CanvasCodes
{
    /// <summary>No start node, or more than one: a start is a non-end node with no incoming <c>success</c> edge.</summary>
    public const string Start = "CANVAS_START";

    /// <summary>A node the start doesn't reach along <c>success</c> edges.</summary>
    public const string Unreachable = "CANVAS_UNREACHABLE";

    /// <summary>A cycle of <c>success</c> edges (loops go through <c>reject</c> or <c>veto</c> edges).</summary>
    public const string Cycle = "CANVAS_CYCLE";

    /// <summary>A non-end node with no outgoing <c>success</c> edge.</summary>
    public const string DeadEnd = "CANVAS_DEAD_END";

    /// <summary>An edge that can't be: from an end, to an unknown node, a second <c>success</c> edge out of a node, a
    /// <c>reject</c> edge not from a gate or not to an upstream node, a <c>veto</c> edge not from an agent with veto agents
    /// or not to an upstream node or the completed end, a <c>success</c> edge into the failed end.</summary>
    public const string Edge = "CANVAS_EDGE";

    /// <summary>An input artefact no upstream node produces that isn't <c>input: true</c> or <c>scope: project</c>.</summary>
    public const string Input = "CANVAS_INPUT";

    /// <summary>A flow node whose flow can't compile here (<see cref="FlowCompiler.FlowCode"/>).</summary>
    public const string Flow = FlowCompiler.FlowCode;

    public static IReadOnlyList<string> All { get; } = [Start, Unreachable, Cycle, DeadEnd, Edge, Input, Flow];
}
