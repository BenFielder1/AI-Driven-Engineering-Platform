using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Tests.Pipelines;
using static Tevrin.Engine.Tests.Graph.GraphTestSupport;

namespace Tevrin.Engine.Tests.Graph;

/// <summary>FR-449: <see cref="DefinitionGraph.From"/> on the engine fixtures and the §4.106 example.</summary>
public class DefinitionGraphFixtureTests
{
    /// <summary>§4.106's example (the canvas golden file arrives with M92): draft, a review gate, done.</summary>
    private const string CanvasExample = """
        pipeline: canvas-review
        version: 1
        title: Canvas review
        trigger: { kind: manual }
        approval_modes: [strict]
        start: [draft]
        artifacts:
          brief: { title: Brief, format: markdown, approval: auto_lock, cascade: downstream, input: true }
          post_draft: { title: Post draft, format: markdown, approval: required, cascade: downstream }
        statuses:
          draft: { generic: active }
          review: { generic: active }
          done: { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: draft
            agent: { key: writer, prompt: writer }
            agents:
              - { key: editor, job_type: editor, prompt: editor }
            inputs: [brief]
            output: post_draft
            validate:
              - { agent: editor }
            on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }
          - id: review
            title: Review
            status: review
            gate: { type: post_approval, modes: [strict], approves: post_draft }
            on_reject: draft

        """;

    [Fact]
    public void FR449_the_canvas_example_has_three_nodes_and_three_edges()
    {
        var graph = DefinitionGraph.From(Parse(CanvasExample));

        Assert.Equal([("draft", GraphNodeKind.Agent), ("review", GraphNodeKind.Gate), ("done", GraphNodeKind.End)], graph.Nodes.Select(n => (n.Id, n.Kind)));
        Assert.Equal(["draft->review:success", "review->done:success", "review->draft:reject"], EdgeIds(graph));
        Assert.Equal(("post_approval", "post_draft"), (graph.FindNode("review")!.Gate!.Type, graph.FindNode("review")!.Gate!.Approves));
    }

    [Fact]
    public void FR449_a_map_stage_groups_its_items_and_reduce()
    {
        var graph = Fixture("fixture-qa.pipeline.yaml");

        var group = graph.FindGroup("score")!;
        Assert.Equal(GraphGroupKind.Map, group.Kind);
        var branch = Assert.Single(group.Branches);
        Assert.Equal("items", branch.Id);
        Assert.Equal(["score/items", "score/reduce"], branch.NodeIds);
        Assert.Equal(("qa-scorer", "qa-summariser"), (graph.FindNode("score/items")!.Agent, graph.FindNode("score/reduce")!.Agent));
        Assert.Equal(["score->score/items:success", "score/items->score/reduce:success", $"score/reduce->{CompletedEnd(graph)}:success"],
            graph.Edges.Where(e => e.Kind == GraphEdgeKind.Success).Select(e => e.Id));
    }

    [Fact]
    public void FR449_a_conversation_groups_its_participants_and_flows_on_from_the_group()
    {
        var graph = Fixture("fixture-callsim.pipeline.yaml");

        var group = graph.FindGroup("call")!;
        Assert.Equal(GraphGroupKind.Conversation, group.Kind);
        Assert.Equal([("customer", "call/customer", "customer-sim"), ("agent", "call/agent", "support-sim")],
            group.Branches.Select(b => (b.Id, Assert.Single(b.NodeIds), graph.FindNode(b.NodeIds[0])!.Agent)));
        Assert.Equal(["call->completed:success"], EdgeIds(graph));
    }

    [Fact]
    public void FR449_variants_selected_by_an_agent_name_it()
    {
        var graph = Fixture("fixture-variants.pipeline.yaml");

        Assert.Equal("gate", graph.FindGroup("headline")!.Select);
        Assert.Equal("tagline-judge", graph.FindGroup("tagline")!.Select);
        Assert.Equal(["headline/v1->tagline:success", "headline/v2->tagline:success", "headline/v3->tagline:success"], graph.EdgesTo("tagline").Select(e => e.Id));
    }

    [Fact]
    public void FR449_a_veto_to_an_earlier_stage_is_a_veto_edge_back()
    {
        var graph = Fixture("fixture-veto.pipeline.yaml");

        var veto = Assert.Single(graph.Edges, e => e.Kind == GraphEdgeKind.Veto);
        Assert.Equal(("size->propose:veto", null), (veto.Id, veto.Label));
    }

    [Fact]
    public void FR449_a_loop_is_a_route_edge_with_its_cap()
    {
        var graph = Fixture("fixture-review.pipeline.yaml");

        var loop = Assert.Single(graph.Edges, e => e.Kind == GraphEdgeKind.Route);
        Assert.Equal(("check->draft:route", FixturePack.RedraftCycles), (loop.Id, loop.MaxIterations!.Setting));
    }

    [Fact]
    public void FR449_a_fixture_fan_out_flows_into_its_aggregate_stage()
    {
        var graph = Fixture("fixture-forecast.pipeline.yaml");

        Assert.Equal(GraphGroupKind.FanOut, graph.FindGroup("forecast")!.Kind);
        Assert.Equal(graph.FindGroup("forecast")!.Members, graph.EdgesTo("aggregate").Select(e => e.Source));
    }

    [Fact]
    public void FR449_an_end_status_named_like_a_stage_gets_a_prefixed_id()
    {
        var yaml = CanvasExample
            .Replace("done: { generic: completed }", "review: { generic: completed }\n  reviewing: { generic: active }", StringComparison.Ordinal)
            .Replace("  review: { generic: active }\n", string.Empty, StringComparison.Ordinal)
            .Replace("status: review\n", "status: reviewing\n", StringComparison.Ordinal);
        var graph = DefinitionGraph.From(Parse(yaml));

        var end = graph.Nodes.Single(n => n.Kind == GraphNodeKind.End);
        Assert.Equal(("end_review", "review"), (end.Id, end.Status));
        Assert.Contains("review->end_review:success", EdgeIds(graph));
    }

    public static TheoryData<string> FixtureNames() => [.. FixtureDefinitions];

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void FR449_every_fixture_has_each_stage_once_and_no_dangling_edges(string name)
    {
        var definition = Pipelines.Fixtures.Load(name);

        AssertWellFormed(definition, DefinitionGraph.From(definition));
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void FR449_fixture_graphs_are_deterministic(string name) =>
        Assert.Equal(Render(Fixture(name)), Render(Fixture(name)));

    [Fact]
    public void FR449_edges_are_sorted_by_source_then_kind_then_target()
    {
        var graph = DefinitionGraph.From(Official(Tevrin.Packs.Markets.MarketsPack.PipelineId));
        var index = graph.Nodes.Select((n, i) => (n.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);

        var keys = graph.Edges.Select(e => (index[e.Source], (int)e.Kind, index[e.Target])).ToList();
        Assert.Equal(keys.Order(), keys);
    }

    [Fact]
    public void FR449_from_needs_a_definition() =>
        Assert.Throws<ArgumentNullException>(() => DefinitionGraph.From((PipelineDefinition)null!));
}
