using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Packs.Careers;
using Tevrin.Packs.Coach;
using Tevrin.Packs.Forecasting;
using Tevrin.Packs.Markets;
using Tevrin.Packs.Studio;
using static Tevrin.Engine.Tests.Graph.GraphTestSupport;

namespace Tevrin.Engine.Tests.Graph;

/// <summary>FR-449: <see cref="DefinitionGraph.From"/> on the official definitions.</summary>
public class DefinitionGraphOfficialTests
{
    [Fact]
    public void FR449_forecast_has_a_fan_out_group_of_three_forecasters_with_edges_into_the_aggregating_stage()
    {
        var graph = DefinitionGraph.From(Official(ForecastingPack.ForecastPipelineId));

        Assert.Equal(
            ["snapshot", "price", "news", "forecast", "forecast/forecaster-base-rate", "forecast/forecaster-news", "forecast/forecaster-skeptic",
                "combine", "brief", "resolve", "forecasted", "failed"],
            graph.Nodes.Select(n => n.Id));

        var group = graph.FindGroup("forecast")!;
        Assert.Equal(GraphGroupKind.FanOut, group.Kind);
        Assert.Equal(["forecaster-base-rate", "forecaster-news", "forecaster-skeptic"], group.Branches.Select(b => b.Id));
        Assert.Equal(GraphNodeKind.FanOut, graph.FindNode("forecast")!.Kind);
        foreach (var branch in group.Branches)
        {
            var node = graph.FindNode(Assert.Single(branch.NodeIds))!;
            Assert.Equal((GraphNodeKind.Agent, "forecast", "forecast", branch.Id, branch.Id), (node.Kind, node.StageId, node.Group, node.Branch, node.Agent));
            Assert.Contains($"forecast->{node.Id}:success", EdgeIds(graph));
            Assert.Contains($"{node.Id}->combine:success", EdgeIds(graph));
        }

        // combine aggregates the fan-out: only the branches flow into it.
        Assert.Equal("forecast", graph.FindNode("combine")!.Stage!.Aggregate!.From);
        Assert.Equal(group.Members.Order(StringComparer.Ordinal), graph.EdgesTo("combine").Select(e => e.Source).Order(StringComparer.Ordinal));

        Assert.Equal(
        [
            "snapshot->price:success", "snapshot->forecasted:veto",
            "price->news:success",
            "news->forecast:success",
            "forecast->forecast/forecaster-base-rate:success", "forecast->forecast/forecaster-news:success",
            "forecast->forecast/forecaster-skeptic:success", "forecast->failed:invalid",
            "forecast/forecaster-base-rate->combine:success", "forecast/forecaster-news->combine:success",
            "forecast/forecaster-skeptic->combine:success",
            "combine->brief:success",
            "brief->forecasted:success",
            "forecasted->resolve:follow_up",
        ], EdgeIds(graph));

        Assert.Equal("every 1d for 400d", graph.Edges.Single(e => e.Kind == GraphEdgeKind.FollowUp).Label);
        Assert.Equal(OnVetoDefinition.Vetoed, graph.Edges.Single(e => e.Kind == GraphEdgeKind.Veto).Label);
        Assert.True(graph.FindNode("resolve")!.FollowUp);
        Assert.Empty(graph.EdgesFrom("resolve"));
        Assert.True(graph.FindNode("snapshot")!.Start);
        Assert.Equal((GraphNodeKind.End, GenericRunStatus.Completed), (graph.FindNode("forecasted")!.Kind, graph.FindNode("forecasted")!.EndStatus));
        Assert.Equal(GenericRunStatus.Failed, graph.FindNode("failed")!.EndStatus);
    }

    [Fact]
    public void FR449_sdlc_has_every_stage_once_its_gates_on_the_stages_they_guard_and_the_review_loop()
    {
        var definition = Official(SdlcPack.PipelineId);
        var graph = DefinitionGraph.From(definition);

        AssertWellFormed(definition, graph);
        Assert.Equal(["analysis", "refinement", "specification", "planning", "execution", "review", "release", "released", "failed"], graph.Nodes.Select(n => n.Id));
        Assert.Equal(["analysis", "refinement"], graph.Nodes.Where(n => n.Start).Select(n => n.Id));
        Assert.Equal(
            [GraphNodeKind.Agent, GraphNodeKind.Agent, GraphNodeKind.Agent, GraphNodeKind.Agent, GraphNodeKind.Manual, GraphNodeKind.Agent, GraphNodeKind.Gate],
            graph.Nodes.Where(n => n.Stage is not null).Select(n => n.Kind));

        // Each gate is its stage's entry gate.
        Assert.Equal(
            [("planning", "spec_approval", "technical_specification"), ("execution", "plan_approval", "implementation_plan"), ("release", "pre_release", null)],
            graph.Nodes.Where(n => n.Gate is not null).Select(n => (n.Id, n.Gate!.Type, n.Gate.Approves)));
        Assert.Equal([ApprovalMode.Strict], graph.FindNode("execution")!.Gate!.Modes);

        Assert.Equal(
            ["analysis->refinement:success", "refinement->specification:success", "specification->planning:success", "planning->execution:success",
                "execution->review:success", "review->release:success", "release->released:success"],
            graph.Edges.Where(e => e.Kind == GraphEdgeKind.Success).Select(e => e.Id));

        // The SDLC declares no on_reject (its gate rejections are the host's), so it has no reject edge; its backward move
        // is the review loop.
        Assert.DoesNotContain(graph.Edges, e => e.Kind == GraphEdgeKind.Reject);
        var loop = Assert.Single(graph.Edges, e => e.Kind == GraphEdgeKind.Route);
        Assert.Equal(("review->execution:route", "Review cycle", SdlcPack.ReviewCycles), (loop.Id, loop.Label, loop.MaxIterations!.Setting));

        Assert.Equal(["analysis", "refinement", "specification", "planning", "review"],
            graph.Edges.Where(e => e.Kind == GraphEdgeKind.Invalid).Select(e => e.Source));
    }

    [Fact]
    public void FR449_job_application_review_gate_rejects_back_to_the_tailor()
    {
        var graph = DefinitionGraph.From(Official(CareersPack.ApplicationPipelineId));
        var end = CompletedEnd(graph);

        Assert.Equal("tracked", end);
        var review = graph.FindNode("review")!;
        Assert.Equal((GraphNodeKind.Gate, "application_approval", "application_pack"), (review.Kind, review.Gate!.Type, review.Gate.Approves));

        var reject = Assert.Single(graph.Edges, e => e.Kind == GraphEdgeKind.Reject);
        Assert.Equal(("review->tailor:reject", 4), (reject.Id, reject.MaxIterations!.Value));
        Assert.Equal(["render->review:success", "review->track:success", "track->tracked:success"],
            graph.Edges.Where(e => e.Source is "render" or "review" or "track" && e.Kind == GraphEdgeKind.Success).Select(e => e.Id));
        Assert.Equal(["scout->tracked:veto", "score->tracked:veto"], graph.Edges.Where(e => e.Kind == GraphEdgeKind.Veto).Select(e => e.Id));
        Assert.DoesNotContain(graph.Edges, e => e.Kind == GraphEdgeKind.Invalid);
        Assert.DoesNotContain(graph.Nodes, n => n.EndStatus == GenericRunStatus.Failed);
        Assert.Equal(GraphNodeKind.Handler, graph.FindNode("render")!.Kind);
    }

    [Fact]
    public void FR449_content_studio_routes_back_from_the_editor_and_groups_the_package_variants()
    {
        var graph = DefinitionGraph.From(Official(StudioPack.PipelineId));

        Assert.Equal(["edit->research:route", "edit->write:route"], graph.Edges.Where(e => e.Kind == GraphEdgeKind.Route).Select(e => e.Id));

        var variants = graph.FindGroup("package")!;
        Assert.Equal((GraphGroupKind.Variants, "gate"), (variants.Kind, variants.Select));
        Assert.Equal(["v1", "v2", "v3"], variants.Branches.Select(b => b.Id));
        Assert.Equal(["package/v1", "package/v2", "package/v3"], variants.Members);
        Assert.All(variants.Members, m => Assert.Equal("packager", graph.FindNode(m)!.Agent));
        Assert.Equal(["package/v1->render:success", "package/v2->render:success", "package/v3->render:success"],
            graph.EdgesTo("render").Select(e => e.Id));
        Assert.Equal(["edit->package:success"], graph.EdgesTo("package").Select(e => e.Id));

        Assert.Equal("review->write:reject", Assert.Single(graph.Edges, e => e.Kind == GraphEdgeKind.Reject).Id);
        Assert.Equal("review->produced:success", Assert.Single(graph.EdgesFrom("review"), e => e.Kind == GraphEdgeKind.Success).Id);
        Assert.Equal("scout->produced:veto", Assert.Single(graph.Edges, e => e.Kind == GraphEdgeKind.Veto).Id);
        Assert.Equal(["package->failed:invalid"], graph.Edges.Where(e => e.Kind == GraphEdgeKind.Invalid).Select(e => e.Id));
    }

    [Fact]
    public void FR449_market_research_has_parallel_cases_a_veto_and_follow_ups()
    {
        var graph = DefinitionGraph.From(Official(MarketsPack.PipelineId));

        var cases = graph.FindGroup("cases")!;
        Assert.Equal(GraphGroupKind.Parallel, cases.Kind);
        Assert.Equal([("0", "Bull case", "bull"), ("1", "Bear case", "bear")], cases.Branches.Select(b => (b.Id, b.Label, Assert.Single(b.NodeIds))));
        Assert.Equal(["bull_rebut", "bear_rebut"], graph.FindGroup("rebuttals")!.Members);
        Assert.Equal(("cases", "0"), (graph.FindNode("bull")!.Group, graph.FindNode("bull")!.Branch));

        Assert.Equal(["scan->cases:success"], graph.EdgesTo("cases").Select(e => e.Id));
        Assert.Equal(["cases->bull:success", "cases->bear:success"], graph.EdgesFrom("cases").Select(e => e.Id));
        Assert.Equal(["bull->rebuttals:success", "bear->rebuttals:success"], graph.EdgesTo("rebuttals").Select(e => e.Id));
        Assert.Equal(["bull_rebut->propose:success", "bear_rebut->propose:success"], graph.EdgesTo("propose").Where(e => e.Kind == GraphEdgeKind.Success).Select(e => e.Id));

        Assert.Equal(["snapshot->researched:veto", "propose->researched:veto"], graph.Edges.Where(e => e.Kind == GraphEdgeKind.Veto).Select(e => e.Id));
        Assert.Equal("review->propose:reject", Assert.Single(graph.Edges, e => e.Kind == GraphEdgeKind.Reject).Id);
        Assert.Equal(["bull", "bear", "bull_rebut", "bear_rebut"], graph.Edges.Where(e => e.Kind == GraphEdgeKind.Invalid).Select(e => e.Source));

        // The main flow ends at record; grade and postmortem run after the run completes.
        Assert.Equal("record->researched:success", Assert.Single(graph.EdgesFrom("record")).Id);
        Assert.Equal(
            [("researched->grade:follow_up", "every 1d for 45d"), ("researched->postmortem:follow_up", "after 32d")],
            graph.Edges.Where(e => e.Kind == GraphEdgeKind.FollowUp).Select(e => (e.Id, e.Label)));
        Assert.Equal(["grade", "postmortem"], graph.Nodes.Where(n => n.FollowUp).Select(n => n.Id));
    }

    [Fact]
    public void FR449_impulse_coach_is_linear_through_its_review_gate()
    {
        var graph = DefinitionGraph.From(Official(CoachPack.PipelineId));

        Assert.Equal(["analyse->plan:success", "plan->review:success", "review->write:success", "write->coached:success"], EdgeIds(graph));
        Assert.Equal(["analyse", "plan", "review", "write", "coached"], graph.Nodes.Select(n => n.Id));
        var review = graph.FindNode("review")!;
        Assert.Equal((GraphNodeKind.Gate, "plan_approval", "plan_draft"), (review.Kind, review.Gate!.Type, review.Gate.Approves));
        Assert.Empty(graph.Groups);
    }

    public static TheoryData<string> OfficialIds() => [.. OfficialPipelines];

    [Theory]
    [MemberData(nameof(OfficialIds))]
    public void FR449_every_official_definition_has_each_stage_once_and_no_dangling_edges(string pipelineId)
    {
        var definition = Official(pipelineId);

        AssertWellFormed(definition, DefinitionGraph.From(definition));
    }

    [Theory]
    [MemberData(nameof(OfficialIds))]
    public void FR449_the_graph_is_deterministic(string pipelineId)
    {
        var first = DefinitionGraph.From(Official(pipelineId));
        var second = DefinitionGraph.From(Official(pipelineId));

        Assert.Equal(Render(first), Render(second));
        Assert.Equal(Render(first), Render(DefinitionGraph.From(Official(pipelineId))));
    }
}
