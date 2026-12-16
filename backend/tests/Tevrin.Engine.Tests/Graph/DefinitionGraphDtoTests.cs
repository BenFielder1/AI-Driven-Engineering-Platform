using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Packs.Forecasting;
using static Tevrin.Engine.Tests.Graph.GraphTestSupport;

namespace Tevrin.Engine.Tests.Graph;

/// <summary>FR-449: the definition graph endpoint's DTO is the domain graph, field for field and in the same order.</summary>
public sealed class DefinitionGraphDtoTests
{
    [Fact]
    public void FR449_forecast_dto_has_the_fan_out_group_of_three_branches_with_edges_into_combine()
    {
        var dto = DefinitionGraphDtoMapper.ToDto(DefinitionGraph.From(Official(ForecastingPack.ForecastPipelineId)));

        var group = Assert.Single(dto.Groups, g => g.Id == "forecast");
        Assert.Equal(GraphGroupKind.FanOut, group.Kind);
        Assert.Null(group.Selection);
        Assert.Equal(["forecaster-base-rate", "forecaster-news", "forecaster-skeptic"], group.Branches.Select(b => b.Id));
        Assert.Equal(GraphNodeKind.FanOut, dto.Nodes.Single(n => n.Id == "forecast").Kind);

        foreach (var branch in group.Branches)
        {
            var member = Assert.Single(branch.NodeIds);
            var node = dto.Nodes.Single(n => n.Id == member);
            Assert.Equal(("forecast", "forecast", branch.Id, branch.Id), (node.StageId, node.GroupId, node.Branch, node.Agent));
            var edge = Assert.Single(dto.Edges, e => e.Source == member && e.Target == "combine");
            Assert.Equal((GraphEdgeKind.Success, $"{member}->combine:success"), (edge.Kind, edge.Id));
        }
    }

    [Fact]
    public void FR449_follow_up_edges_keep_the_follow_up_kind_and_wire_id()
    {
        var dto = DefinitionGraphDtoMapper.ToDto(DefinitionGraph.From(Official(ForecastingPack.ForecastPipelineId)));

        var edge = Assert.Single(dto.Edges, e => e.Kind == GraphEdgeKind.FollowUp);
        Assert.Equal(("forecasted->resolve:follow_up", "forecasted", "resolve"), (edge.Id, edge.Source, edge.Target));
        Assert.True(dto.Nodes.Single(n => n.Id == "resolve").IsFollowUp);
        var end = dto.Nodes.Single(n => n.Id == "forecasted");
        Assert.Equal((GraphNodeKind.End, GenericRunStatus.Completed, (string?)null), (end.Kind, end.EndStatus, end.StageId));
    }

    [Theory]
    [MemberData(nameof(Pipelines))]
    public void FR449_dto_keeps_the_graph_order_and_every_field(string pipelineId)
    {
        var graph = DefinitionGraph.From(Official(pipelineId));
        var dto = DefinitionGraphDtoMapper.ToDto(graph);

        Assert.Equal(graph.Nodes.Select(n => n.Id), dto.Nodes.Select(n => n.Id));
        Assert.Equal(EdgeIds(graph), dto.Edges.Select(e => e.Id));
        Assert.Equal(graph.Groups.Select(g => g.Id), dto.Groups.Select(g => g.Id));

        foreach (var (node, mapped) in graph.Nodes.Zip(dto.Nodes))
        {
            Assert.Equal(
                (node.Kind, node.Title, node.StageId, node.Group, node.Branch, node.Status, node.EndStatus, node.Start, node.FollowUp, node.Agent, node.Handler),
                (mapped.Kind, mapped.Title, mapped.StageId, mapped.GroupId, mapped.Branch, mapped.Status, mapped.EndStatus, mapped.IsStart, mapped.IsFollowUp, mapped.Agent, mapped.Handler));
            Assert.Equal(
                (node.Gate?.Type, node.Gate?.Approves, node.Gate?.Description, string.Join(',', node.Gate?.Modes ?? [])),
                (mapped.Gate?.Type, mapped.Gate?.Approves, mapped.Gate?.Description, string.Join(',', mapped.Gate?.Modes ?? [])));
        }

        foreach (var (edge, mapped) in graph.Edges.Zip(dto.Edges))
        {
            Assert.Equal(
                (edge.Source, edge.Target, edge.Kind, edge.Label, edge.MaxIterations?.Value, edge.MaxIterations?.Setting),
                (mapped.Source, mapped.Target, mapped.Kind, mapped.Label, mapped.MaxIterations, mapped.MaxIterationsSetting));
        }

        foreach (var (group, mapped) in graph.Groups.Zip(dto.Groups))
        {
            Assert.Equal((group.Kind, group.Select), (mapped.Kind, mapped.Selection));
            Assert.Equal(
                group.Branches.Select(b => $"{b.Id}={b.Label}:{string.Join(',', b.NodeIds)}"),
                mapped.Branches.Select(b => $"{b.Id}={b.Label}:{string.Join(',', b.NodeIds)}"));
        }
    }

    [Fact]
    public void FR449_the_dto_is_stable_for_the_same_definition()
    {
        var first = DefinitionGraphDtoMapper.ToDto(DefinitionGraph.From(Official(ForecastingPack.ForecastPipelineId)));
        var second = DefinitionGraphDtoMapper.ToDto(DefinitionGraph.From(Official(ForecastingPack.ForecastPipelineId)));

        Assert.Equal(first.Nodes.Select(n => n.Id), second.Nodes.Select(n => n.Id));
        Assert.Equal(first.Edges.Select(e => e.Id), second.Edges.Select(e => e.Id));
        Assert.Equal(first.Groups.Select(g => g.Id), second.Groups.Select(g => g.Id));
    }

    public static TheoryData<string> Pipelines() => new(OfficialPipelines);
}
