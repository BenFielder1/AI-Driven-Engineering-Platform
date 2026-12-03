using System.Net;
using System.Net.Http.Json;
using Tevrin.Engine.Api;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-396, §4.86 (0.9.0, M78): a variants stage as a declared outcome's target scores the selected variant.</summary>
public sealed partial class VariantDriverTests
{
    [Fact]
    public async Task FR396_a_variants_target_where_v2_was_selected_scores_v2s_producer()
    {
        await using var app = App(factory, "v1").App;
        using var fixture = await ProjectApi.EngineFixtureAsync(app, "flow");
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = FlowFixturePack.VariantsScored, approvalMode = "advisory", inputs = new { product = "A kettle that boils in ten seconds." } },
                Ct),
            HttpStatusCode.Created);
        var gate = await AtGateAsync(app, fixture, run.Id);
        await ProjectApi.ReadAsync<PipelineGateDto>(await fixture.Owner.Client.PostAsJsonAsync(Approve(run.Id, gate.Id), new { choice = "v2" }, Ct));
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var created = await ProjectApi.ReadAsync<OutcomeScoreDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{run.Id}/outcomes", new { metric = "clicks", value = 12 }, Ct),
            HttpStatusCode.Created);

        // The promoted plain version keeps v2's producer, which is the score's agent run.
        var v2 = (await ArtifactsAsync(app, run.Id, "headline")).Single(a => a.Variant == "v2");
        Assert.Equal((v2.AgentRunId, 12d, (string?)null, true), (created.Target.AgentRunId, created.Score, created.Branch, created.Declared));
    }
}
