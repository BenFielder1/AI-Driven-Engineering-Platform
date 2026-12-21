using System.Net.Http.Json;
using Tevrin.Api.Features.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Markets;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-624, FR-622 (1.1.0 M131): a project copy of the market research desk keeps its official pack's built-ins: the
/// <c>markets.price-snapshot</c> handler and the <c>markets.case-grounding</c> guard run under the copy's run, which is
/// pinned to the copy's version, and the edited scanner prompt is what the provider gets.
/// </summary>
public sealed partial class MarketsPackTests
{
    [Fact]
    public async Task FR624_FR622_a_markets_copy_runs_its_kept_built_ins_and_its_edited_scanner()
    {
        const string Edit = "Name the sector of every candidate.";
        var script = new Script();
        var prices = new FakePriceHistory();
        await using var app = App(script, prices);
        using var fixture = await DeskAsync(app);
        var path = $"/api/engine-projects/{fixture.Project.Id}/pack/agents/{MarketsAgents.Scanner}";
        var scanner = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync(path, Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(
            await fixture.Contributor.Client.PutAsJsonAsync(path, new { title = scanner.Title, prompt = scanner.Prompt + "\n\n" + Edit, version = scanner.Version }, Ct));

        var runId = await RunAsync(app, fixture);

        var row = await RowAsync(app, runId);
        Assert.NotNull(row.PackVersionId);
        Assert.True(row.Status == GenericRunStatus.Completed, await AgentJobs.WhyAsync(app, fixture.Project.Id, runId));
        Assert.NotEmpty(prices.Requests); // markets.price-snapshot (a kept handler) read the prices
        Assert.Single(await ArtifactsAsync(app, runId, MarketsArtifacts.PriceSnapshot));
        Assert.Contains(Edit, Assert.Single(script.Scanner.Prompts), StringComparison.Ordinal);
        Assert.Single(script.Bull.Prompts); // the scan passed markets.case-grounding (a kept guard), so the cases ran
    }
}
