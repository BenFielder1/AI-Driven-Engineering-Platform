using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Forecasting;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-449: <c>GET /api/pipelines/{pipelineId}/definitions/{hash}/graph</c>, read like the definition (signed-in users).</summary>
[Collection(ApiTestGroup.Name)]
public sealed class DefinitionGraphApiTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Uri Url(string path) => new(path, UriKind.Relative);

    [Fact]
    public async Task FR449_the_endpoint_returns_forecasts_graph_for_its_hash_and_404_for_an_unknown_one()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var pipelines = await ProjectApi.ReadAsync<List<PipelineSummaryDto>>(await fixture.Viewer.Client.GetAsync(Url("/api/pipelines"), Ct));
        var forecast = Assert.Single(pipelines, p => p.Id == ForecastingPack.ForecastPipelineId);

        Assert.True(factory.Services.GetRequiredService<PipelineRegistryHost>().Registry!.TryGet(ForecastingPack.ForecastPipelineId, out var loaded));
        var expected = DefinitionGraphDtoMapper.ToDto(DefinitionGraph.From(loaded.Definition!));

        var path = $"/api/pipelines/{ForecastingPack.ForecastPipelineId}/definitions/{forecast.Hash}/graph";
        using var response = await fixture.Viewer.Client.GetAsync(Url(path), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync(Ct);
        var graph = await ProjectApi.ReadAsync<DefinitionGraphDto>(await fixture.Viewer.Client.GetAsync(Url(path), Ct));

        Assert.Equal(expected.Nodes.Select(n => n.Id), graph.Nodes.Select(n => n.Id));
        Assert.Equal(expected.Edges.Select(e => e.Id), graph.Edges.Select(e => e.Id));
        Assert.Equal(expected.Groups.Select(g => g.Id), graph.Groups.Select(g => g.Id));
        var group = Assert.Single(graph.Groups, g => g.Id == "forecast");
        Assert.Equal(GraphGroupKind.FanOut, group.Kind);
        Assert.Equal(3, group.Branches.Count);
        Assert.All(group.Branches, b => Assert.Contains(graph.Edges, e => e.Source == b.NodeIds[^1] && e.Target == "combine"));

        // FR-449: kinds on the wire are snake_case.
        using var json = JsonDocument.Parse(raw);
        Assert.Contains(json.RootElement.GetProperty("edges").EnumerateArray(), e => e.GetProperty("kind").GetString() == "follow_up");
        Assert.Contains(json.RootElement.GetProperty("groups").EnumerateArray(), g => g.GetProperty("kind").GetString() == "fan_out");

        await Problems.AssertAsync(
            await fixture.Viewer.Client.GetAsync(Url($"/api/pipelines/{ForecastingPack.ForecastPipelineId}/definitions/{new string('0', 64)}/graph"), Ct),
            HttpStatusCode.NotFound,
            ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await fixture.Viewer.Client.GetAsync(Url($"/api/pipelines/unknown-pipeline/definitions/{forecast.Hash}/graph"), Ct),
            HttpStatusCode.NotFound,
            ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR449_anonymous_callers_get_401()
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(Url($"/api/pipelines/{ForecastingPack.ForecastPipelineId}/definitions/{new string('0', 64)}/graph"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
