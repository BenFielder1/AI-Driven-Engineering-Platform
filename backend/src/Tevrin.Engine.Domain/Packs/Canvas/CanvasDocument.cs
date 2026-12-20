using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>FR-459, §4.106: what a canvas node is. Each compiles to a stage (an <c>end</c> to a final status). FR-515,
/// FR-516 (M95): <see cref="Compute"/> (the palette's Compute node) and <see cref="Fetch"/> (its Data source node) run a
/// pack rule as a handler stage (<c>compute: &lt;key&gt;</c>, <c>fetch: &lt;key&gt;</c>).</summary>
public enum CanvasNodeType
{
    Agent = 0,
    Gate = 1,
    Flow = 2,
    End = 3,
    Compute = 4,
    Fetch = 5,

    /// <summary>FR-618 (1.1.0): the palette's Render node, a template rule writing a Markdown or text artefact
    /// (<c>render: &lt;key&gt;</c>).</summary>
    Render = 6,
}

/// <summary>FR-515, FR-516, FR-618: the rule nodes (Compute, Data source, Render) and the rule type each runs.</summary>
public static class CanvasRuleNodes
{
    /// <summary>Whether <paramref name="type"/> runs a rule as a handler stage.</summary>
    public static bool IsRuleNode(CanvasNodeType type) => type is CanvasNodeType.Compute or CanvasNodeType.Fetch or CanvasNodeType.Render;

    /// <summary>The rule type a rule node runs.</summary>
    public static UserPackRuleType RuleTypeOf(CanvasNodeType type) => type switch
    {
        CanvasNodeType.Fetch => UserPackRuleType.Fetch,
        CanvasNodeType.Render => UserPackRuleType.Render,
        _ => UserPackRuleType.Compute,
    };

    /// <summary>The node that runs a rule of <paramref name="type"/>.</summary>
    public static CanvasNodeType NodeTypeOf(UserPackRuleType type) => type switch
    {
        UserPackRuleType.Fetch => CanvasNodeType.Fetch,
        UserPackRuleType.Render => CanvasNodeType.Render,
        _ => CanvasNodeType.Compute,
    };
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
/// FR-461, FR-513 (M95, D-1.0.0-57): one entry of a node's <c>validators</c>, <c>veto</c> or <c>requires</c>: an agent of the
/// pack (written as its key, a JSON string) or a check rule of the pack (written <c>{ "rule": "&lt;key&gt;" }</c>). Exactly
/// one of <see cref="Agent"/> and <see cref="Rule"/> is set; <c>requires</c> holds rules only.
/// </summary>
public sealed record CanvasCheck(string? Agent, string? Rule)
{
    public static CanvasCheck OfAgent(string key) => new(key, null);

    public static CanvasCheck OfRule(string key) => new(null, key);
}

/// <summary>
/// FR-459, FR-461, §4.106: a node's settings. Which fields apply depends on the node's type:
/// <list type="bullet">
/// <item><c>agent</c>: <see cref="Agent"/>, <see cref="Inputs"/>, <see cref="Output"/>, <see cref="Validators"/>,
/// <see cref="OnInvalid"/>, <see cref="Veto"/>, <see cref="Requires"/>, <see cref="ToolPolicy"/>. A validator, veto or
/// requirement may be a check rule (<see cref="CanvasCheck"/>, FR-513).</item>
/// <item><c>compute</c> and <c>fetch</c> (FR-515, FR-516): <see cref="Rule"/> (a <c>compute</c> or <c>fetch</c> rule of the
/// pack), <see cref="Output"/>, <see cref="Inputs"/> (when empty, the artefacts the rule reads, required ones, in declared
/// order) and <see cref="Requires"/>.</item>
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

    public IReadOnlyList<CanvasCheck> Validators { get; init; } = [];

    public CanvasOnInvalid? OnInvalid { get; init; }

    public IReadOnlyList<CanvasCheck> Veto { get; init; } = [];

    /// <summary>FR-513 (M95): check rules that must find nothing before the stage starts (<c>requires: [{ rule }]</c>).</summary>
    public IReadOnlyList<CanvasCheck> Requires { get; init; } = [];

    /// <summary>FR-515, FR-516 (M95): a <c>compute</c> or <c>fetch</c> node's rule key.</summary>
    public string? Rule { get; init; }

    public ToolTier? ToolPolicy { get; init; }

    public string? GateType { get; init; }

    public string? Approves { get; init; }

    public IReadOnlyList<ApprovalMode> Modes { get; init; } = [];

    public string? Description { get; init; }

    public string? Flow { get; init; }

    public string? BranchOutput { get; init; }

    public IReadOnlyDictionary<string, string> BranchOutputs { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public GenericRunStatus? Status { get; init; }

    /// <summary>The agents among <see cref="Validators"/> and <see cref="Veto"/>, in that order (each bound under
    /// <c>agents:</c>).</summary>
    public IEnumerable<string> CheckAgents => Validators.Concat(Veto).Select(c => c.Agent).OfType<string>();
}

/// <summary>FR-459: one node. <see cref="Id"/> is the stage id (<c>^[a-z][a-z0-9_]{1,39}$</c>); an end's id is its status
/// name.</summary>
public sealed record CanvasNode(string Id, CanvasNodeType Type, CanvasPosition Position, CanvasNodeData Data)
{
    /// <summary>FR-513: the rules the node names where the compiler emits them: an agent node's requirements', validators'
    /// and veto entries' rules; a compute or fetch node's requirements' rules and its <see cref="CanvasNodeData.Rule"/>.
    /// Entries a node type has no place for aren't counted (the compiler reports them, <c>DEF_PARSE</c>).</summary>
    public IEnumerable<string> RuleKeys => Type switch
    {
        CanvasNodeType.Agent => Data.Requires.Concat(Data.Validators).Concat(Data.Veto).Select(c => c.Rule).OfType<string>(),
        CanvasNodeType.Compute or CanvasNodeType.Fetch or CanvasNodeType.Render => Data.Requires.Select(c => c.Rule).Append(Data.Rule).OfType<string>(),
        _ => [],
    };
}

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
