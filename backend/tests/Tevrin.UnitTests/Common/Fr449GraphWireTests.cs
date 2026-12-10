using System.Text.Json;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Platform.Json;

namespace Tevrin.UnitTests.Common;

/// <summary>FR-449 (§4.106): the graph's kinds go on the wire in snake_case, as the host's JSON options write them.</summary>
public sealed class Fr449GraphWireTests
{
    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web) { Converters = { new DomainEnumJsonConverter() } };

    [Fact]
    public void FR449_graph_kinds_serialise_in_snake_case()
    {
        var dto = new DefinitionGraphDto(
            [
                new DefinitionGraphNodeDto("forecast", GraphNodeKind.FanOut, "Forecast") { StageId = "forecast", IsStart = true },
                new DefinitionGraphNodeDto("forecasted", GraphNodeKind.End, "Forecasted") { EndStatus = GenericRunStatus.Completed },
            ],
            [new DefinitionGraphEdgeDto("forecasted->resolve:follow_up", "forecasted", "resolve", GraphEdgeKind.FollowUp)],
            [new DefinitionGraphGroupDto("forecast", GraphGroupKind.FanOut, [new DefinitionGraphBranchDto("a", "A", ["forecast/a"])])]);

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(dto, ApiJson));
        var root = json.RootElement;

        Assert.Equal("fan_out", root.GetProperty("nodes")[0].GetProperty("kind").GetString());
        Assert.True(root.GetProperty("nodes")[0].GetProperty("isStart").GetBoolean());
        Assert.Equal("end", root.GetProperty("nodes")[1].GetProperty("kind").GetString());
        Assert.Equal("completed", root.GetProperty("nodes")[1].GetProperty("endStatus").GetString());
        Assert.Equal("follow_up", root.GetProperty("edges")[0].GetProperty("kind").GetString());
        Assert.Equal("fan_out", root.GetProperty("groups")[0].GetProperty("kind").GetString());
        Assert.Equal("forecast/a", root.GetProperty("groups")[0].GetProperty("branches")[0].GetProperty("nodeIds")[0].GetString());
    }
}
