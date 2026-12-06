using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>
/// FR-459, §4.106 (1.0.0): whether the canvas can express a definition, and the canvas document it lays out as. Pure.
/// <list type="bullet">
/// <item><see cref="Blockers"/>: the constructs only <c>yaml</c> mode has (§4.105: <c>routes</c>, <c>followups</c>,
/// <c>outcomes</c>, <c>from_runs</c>, <c>loop</c>, <c>feedback</c>, plus anything else the canvas has no node or setting
/// for: compiled handlers, guards, a <c>requires</c> entry that isn't a rule, a parallel, fan-out, map, conversation or
/// variants stage written by hand, <c>settings</c>, <c>status_changes</c>, <c>limits</c>, <c>on_success</c>, a stage that is
/// neither an agent, nor only a gate, nor a <c>compute:</c> or <c>fetch:</c> stage). FR-513, FR-515, FR-516 (M95): check rules
/// in <c>validate</c>, <c>veto</c> and <c>requires</c>, and <c>compute:</c> and <c>fetch:</c> stages, are on the canvas; a rule
/// in a follow-up (<c>followups</c>), <c>map</c> or <c>reduce</c> (flow constructs), a conversation's <c>stop</c> or an
/// aggregate's <c>disagreement</c> stays YAML.
/// A flow placed on the canvas compiles to such stages, but YAML doesn't say which pack flow wrote them, so it stays
/// YAML.</item>
/// <item><see cref="Layout"/>: the document of a definition with no blockers: one node per stage in definition order, the
/// completed end (and the failed end, when the definition declares a failed status), the success path, reject and veto
/// edges; deterministic, layered left to right.</item>
/// <item><see cref="ToCanvas"/>, the round trip: the layout, kept only when it compiles back to the same canonical JSON
/// (<see cref="DefinitionHash.CanonicalJson"/>), so switching to canvas mode never changes the definition or its hash.</item>
/// </list>
/// </summary>
public static class CanvasExpressibility
{
    /// <summary>Horizontal distance between layers in <see cref="Layout"/>.</summary>
    public const int LayerWidth = 240;

    /// <summary>Why the canvas can't express <paramref name="definition"/> (empty when it may: the round trip decides). With
    /// the pack's <paramref name="content"/>, also a <c>compute:</c> or <c>fetch:</c> stage with no <c>inputs</c> whose rule
    /// reads required artefacts: a canvas node with no inputs takes those (FR-515), so it can't say "none".</summary>
    public static IReadOnlyList<string> Blockers(PipelineDefinition definition, UserPackContent? content = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var reasons = new List<string>();
        void Add(bool present, string reason)
        {
            if (present && !reasons.Contains(reason, StringComparer.Ordinal))
            {
                reasons.Add(reason);
            }
        }

        Add(definition.FollowUps.Count > 0, "followups");
        Add(definition.Outcomes.Count > 0, "outcomes");
        Add(definition.Settings.Count > 0, "settings");
        Add(definition.StatusChanges.Count > 0, "status_changes");
        Add(definition.Limits is not null, "limits");
        Add(definition.RollbackStatus is not null, "rollback_status");
        foreach (var stage in definition.Stages)
        {
            Add(stage.Routes.Count > 0, "routes");
            Add(stage.FromRuns.Count > 0, "from_runs");
            Add(stage.Loop is not null, "loop");
            Add(stage.Feedback is not null || stage.WritesFeedback.Count > 0, "feedback");
            Add((stage.Handler is not null && !RuleHandlers.IsRule(stage.Handler)) || stage.HandlerInputs is not null || stage.Handlers.Count > 0, "handlers");
            Add(stage.Requires.Any(r => r is not RuleRequirement), "requires");
            Add(stage.Validate.Any(v => v.Guard is not null) || stage.Veto.Any(v => v.Guard is not null), "guards");
            Add(stage.Parallel is not null || stage.FanOut is not null || stage.Aggregate is not null || stage.Map is not null
                || stage.Conversation is not null || stage.Variants is not null, "flow constructs");
            Add(stage.OnSuccess is not null, "on_success");
            Add(stage.Agent is not null && stage.Gate is not null, "a gate on an agent stage");
            Add(stage.Agent is null && stage.Gate is null && stage.Handler is null, "a manual stage");
            Add(content is not null && stage.Inputs.Count == 0 && RuleHandlers.Parse(stage.Handler) is { } named
                && CanvasAnalysis.DefaultInputs(content.Rules.FirstOrDefault(r => string.Equals(r.Key, named.Key, StringComparison.Ordinal))).Count > 0,
                "a compute or fetch stage without inputs whose rule reads artefacts");
        }

        return reasons;
    }

    /// <summary>The canvas document of <paramref name="definition"/>, or <c>null</c> when it has <see cref="Blockers"/>.</summary>
    public static CanvasDocument? Layout(PipelineDefinition definition, UserPackContent? content = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (Blockers(definition, content).Count > 0)
        {
            return null;
        }

        var nodes = new List<CanvasNode>();
        var edges = new List<CanvasEdge>();
        var completed = RunDriverRules.CompletedStatus(definition);
        for (var i = 0; i < definition.Stages.Count; i++)
        {
            var stage = definition.Stages[i];
            nodes.Add(stage.Agent is not null ? AgentNode(stage, i)
                : RuleHandlers.Parse(stage.Handler) is { } rule ? RuleNode(stage, rule.Type, rule.Key, i)
                : GateNode(stage, i));
            var next = i + 1 < definition.Stages.Count ? definition.Stages[i + 1].Id : completed;
            Edge(edges, stage.Id, next, CanvasEdgeKind.Success);
            if (stage.OnReject is { } reject)
            {
                Edge(edges, stage.Id, reject.To, CanvasEdgeKind.Reject, reject.MaxIterations?.Value);
            }

            if (stage.Veto.Count > 0)
            {
                Edge(edges, stage.Id, stage.OnVeto?.To ?? completed, CanvasEdgeKind.Veto);
            }
        }

        var layer = definition.Stages.Count;
        nodes.Add(End(completed, GenericRunStatus.Completed, layer, 0));
        if (definition.Statuses.FirstOrDefault(s => s.Generic == GenericRunStatus.Failed) is { } failed)
        {
            nodes.Add(End(failed.Name, GenericRunStatus.Failed, layer + 1, 0));
        }

        return new CanvasDocument(nodes, edges);
    }

    /// <summary>
    /// The round trip of §4.106: <paramref name="definition"/>'s <see cref="Layout"/> when it compiles (for
    /// <paramref name="content"/>, titled <paramref name="title"/>) to the same canonical JSON, else <c>null</c> (the
    /// pipeline stays in <c>yaml</c> mode).
    /// </summary>
    public static CanvasDocument? ToCanvas(PipelineDefinition definition, UserPackContent content, string title)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(title);
        if (Layout(definition, content) is not { } document)
        {
            return null;
        }

        var compiled = CanvasCompiler.Compile(document, content, definition.Pipeline, title);
        return compiled.IsValid
            && string.Equals(DefinitionHash.CanonicalJson(compiled.Definition!), DefinitionHash.CanonicalJson(definition), StringComparison.Ordinal)
                ? document
                : null;
    }

    private static CanvasNode AgentNode(StageDefinition stage, int layer) =>
        new(stage.Id, CanvasNodeType.Agent, Position(layer, 0), new CanvasNodeData
        {
            Title = stage.Title,
            Agent = stage.Agent!.Prompt ?? stage.Agent.Key,
            Inputs = stage.Inputs,
            Output = stage.Output,
            Validators = [.. stage.Validate.Select(v => Check(v.Agent, v.Rule)).OfType<CanvasCheck>()],
            OnInvalid = stage.OnInvalid is { } invalid ? new CanvasOnInvalid(invalid.MaxAttempts, invalid.Then) : null,
            Veto = [.. stage.Veto.Select(v => Check(v.Agent, v.Rule)).OfType<CanvasCheck>()],
            Requires = Requires(stage),
            ToolPolicy = stage.ToolPolicy?.MaxTier,
        });

    /// <summary>FR-515, FR-516: a <c>compute:</c> or <c>fetch:</c> stage as a Compute or Data source node.</summary>
    private static CanvasNode RuleNode(StageDefinition stage, UserPackRuleType type, string rule, int layer) =>
        new(stage.Id, type == UserPackRuleType.Fetch ? CanvasNodeType.Fetch : CanvasNodeType.Compute, Position(layer, 0), new CanvasNodeData
        {
            Title = stage.Title,
            Rule = rule,
            Inputs = stage.Inputs,
            Output = stage.Output,
            Requires = Requires(stage),
        });

    private static CanvasCheck? Check(string? agent, string? rule) =>
        rule is not null ? CanvasCheck.OfRule(rule) : agent is not null ? CanvasCheck.OfAgent(agent) : null;

    private static List<CanvasCheck> Requires(StageDefinition stage) =>
        [.. stage.Requires.OfType<RuleRequirement>().Select(r => CanvasCheck.OfRule(r.Rule))];

    private static CanvasNode GateNode(StageDefinition stage, int layer) =>
        new(stage.Id, CanvasNodeType.Gate, Position(layer, 0), new CanvasNodeData
        {
            Title = stage.Title,
            GateType = stage.Gate!.Type,
            Approves = stage.Gate.Approves,
            Modes = stage.Gate.Modes,
            Description = stage.Gate.Description,
        });

    private static CanvasNode End(string status, GenericRunStatus generic, int layer, int row) =>
        new(status, CanvasNodeType.End, Position(layer, row), new CanvasNodeData { Title = KeyWords.Humanise(status), Status = generic });

    private static CanvasPosition Position(int layer, int row) => new(layer * LayerWidth, row * 120);

    private static void Edge(List<CanvasEdge> edges, string source, string target, CanvasEdgeKind kind, int? cap = null) =>
        edges.Add(new CanvasEdge($"{source}->{target}:{kind.ToWire()}", source, target, kind) { MaxIterations = cap });
}
