using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Forecasting;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-624, FR-621 (1.1.0 M131): a project copy of the forecasting desk, stored in the database (its rules read back from
/// <c>jsonb</c>), keeps its official Polymarket data sources: they run, and test, with the operator's <c>BASE_URL</c>,
/// with no host confirmation. An edited one is a user pack's data source, which can't use a <c>secret()</c> base, so the
/// edit is refused and nothing is copied.
/// </summary>
public sealed partial class ForecastPackTests
{
    private const string OperatorHost = "gamma.operator.test";

    /// <summary>The fake Polymarket, recording each request's host.</summary>
    private sealed class HostRecorder(FakePredictionMarkets markets) : IHttpToolTransport
    {
        public ConcurrentQueue<string> Hosts { get; } = new();

        public Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            Hosts.Enqueue(request.RequestUri!.Host);
            return markets.SendAsync(request, addresses, maxResponseBytes, cancellationToken);
        }
    }

    private WebApplicationFactory<Program> OperatorApp(Script script, FakePredictionMarkets markets, HostRecorder hosts) =>
        App(script, markets).WithWebHostBuilder(b =>
        {
            b.UseSetting("MarketData:Polymarket:BaseUrl", $"https://{OperatorHost}");
            b.ConfigureTestServices(s => s.AddSingleton<IHttpToolTransport>(hosts));
        });

    private static string PackOf(ProjectFixture fixture) => $"/api/engine-projects/{fixture.Project.Id}/pack";

    [Fact]
    public async Task FR624_FR621_a_forecasting_copy_runs_and_tests_its_kept_data_sources_with_the_operators_secrets()
    {
        var script = new Script();
        var markets = new FakePredictionMarkets();
        var hosts = new HostRecorder(markets);
        await using var app = OperatorApp(script, markets, hosts);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);

        // An edit that has nothing to do with the data sources makes the copy.
        var path = $"{PackOf(fixture)}/agents/{ForecastingAgents.DeskWriter}";
        var writer = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync(path, Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(
            await fixture.Contributor.Client.PutAsJsonAsync(path, new { title = writer.Title, prompt = writer.Prompt + "\n\nBe brief.", version = writer.Version }, Ct));
        Assert.NotNull(await ProjectApi.WithDbAsync(app, db => db.Packs.AsNoTracking().SingleOrDefaultAsync(p => p.ProjectId == fixture.Project.Id, Ct)));

        var runId = await RunAsync(app, fixture);

        Assert.NotNull((await RowAsync(app, runId)).PackVersionId);
        var why = await AgentJobs.WhyAsync(app, fixture.Project.Id, runId);
        Assert.True((await ArtifactsAsync(app, runId, ForecastingArtifacts.Market)).Count == 1, why);
        Assert.Single(await ArtifactsAsync(app, runId, ForecastingArtifacts.MarketPrice));
        Assert.NotEmpty(hosts.Hosts);
        Assert.All(hosts.Hosts, h => Assert.Equal(OperatorHost, h));

        // The rule tester sends it as the run does: the operator's base, no SECRET_REQUIRED for an unconfirmed pack secret.
        hosts.Hosts.Clear();
        var tested = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await fixture.Contributor.Client.PostAsJsonAsync(
            $"{PackOf(fixture)}/rules/polymarket-market/test", new { inputs = new { request = JsonSerializer.Deserialize<JsonElement>(S.Request()) } }, Ct));
        Assert.Empty(tested.Findings);
        Assert.Equal([OperatorHost], hosts.Hosts.Distinct());
    }

    [Fact]
    public async Task FR624_an_edited_kept_data_source_gets_no_operator_secret_so_the_edit_is_refused()
    {
        var markets = new FakePredictionMarkets();
        var hosts = new HostRecorder(markets);
        await using var app = OperatorApp(new Script(), markets, hosts);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, ForecastingPack.PackId);
        var path = $"{PackOf(fixture)}/rules/polymarket-price";
        var rule = await ProjectApi.ReadAsync<PackRuleDto>(await fixture.Viewer.Client.GetAsync(path, Ct));
        var edited = rule.Definition.GetRawText().Replace("\"/{collection}/slug/{slug}\"", "\"/v2/{collection}/slug/{slug}\"", StringComparison.Ordinal);
        Assert.NotEqual(rule.Definition.GetRawText(), edited);

        var problem = await Problems.AssertAsync(
            await fixture.Contributor.Client.PutAsJsonAsync(
                path, new { type = "fetch", title = rule.Title, definition = JsonSerializer.Deserialize<JsonElement>(edited), version = rule.Version }, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);

        Assert.Contains("secret(", problem.GetRawText(), StringComparison.Ordinal);
        Assert.Null(await ProjectApi.WithDbAsync(app, db => db.Packs.AsNoTracking().SingleOrDefaultAsync(p => p.ProjectId == fixture.Project.Id, Ct)));
        Assert.Empty(hosts.Hosts);
    }
}
