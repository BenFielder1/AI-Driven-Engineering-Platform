using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-515, FR-516, FR-517 (1.0.0 M95): an official pack whose stages are a computation (its inputs resolved by the run driver
/// from the rule's own <c>inputs</c>, its output stored as the stage's artefact) and an official data source whose base is
/// a configured secret and whose "not found" maps to <c>MARKET_DATA_NOT_FOUND</c>. The data source is the last stage, so the
/// run completes after it (in the <c>done</c> status); a work-less stage would be a manual stop.
/// </summary>
public sealed class RuleStagesPack : IPipelinePack
{
    public const string PipelineId = "fixture-rule-stages";

    private const string Definition = """
        pipeline: fixture-rule-stages
        version: 1
        title: Fixture rule stages
        trigger: { kind: manual }
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [double]

        artifacts:
          market:  { title: Market, format: json, approval: auto_lock, cascade: none, input: true }
          doubled: { title: Doubled, format: json, approval: auto_lock, cascade: none }
          fetched: { title: Fetched, format: json, approval: auto_lock, cascade: none }

        statuses:
          doubling: { generic: active }
          fetching: { generic: active }
          done:     { generic: completed }

        stages:
          - id: double
            title: Double
            status: doubling
            compute: double
            inputs: [market]
            output: doubled
            requires:
              - { input: market }
          - id: source
            title: Source
            status: fetching
            fetch: market-source
            inputs: [market]
            output: fetched
        """;

    private const string DoubleRule = """
        key: double
        type: compute
        inputs:
          market: { artifact: market }
        output:
          format: compact
          value:
            slug: market.slug
            price: 'market.price * 2'
        """;

    private const string SourceRule = """
        key: market-source
        type: fetch
        inputs:
          market: { artifact: market }
        base: secret("BASE_URL")
        requests:
          - name: found
            path: /markets/{slug}
            params: { slug: market.slug }
            not_found: [404]
        error_codes: { not_found: MARKET_DATA_NOT_FOUND, unavailable: MARKET_DATA_UNAVAILABLE }
        """;

    public string Id => PipelineId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml", Definition);
        registry.AddRule("double.rule.yaml", DoubleRule);
        registry.AddRule("market-source.rule.yaml", SourceRule);
    }
}

[Collection(ApiTestGroup.Name)]
public sealed class RuleStageDriverTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> App(TevrinApiFactory api, ScriptedToolTransport server) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddPipelinePack(new RuleStagesPack());
            s.AddSingleton<IHttpToolTransport>(server);
            s.AddSingleton(new OfficialSecretFallback(RuleStagesPack.PipelineId, "BASE_URL", "Unused:Key", "https://api.acme.test"));
        }));

    private static async Task<Guid> StartAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, string slug)
    {
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = RuleStagesPack.PipelineId, approvalMode = "advisory", inputs = new { market = new { slug, price = 0.25 } } },
                Ct),
            HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return run.Id;
    }

    [Fact]
    public async Task FR515_FR516_the_driver_resolves_the_rules_inputs_stores_the_computation_and_the_data_source_and_completes()
    {
        var server = new ScriptedToolTransport { Body = """{ "slug": "known", "question": "Will it rain?" }""" };
        await using var app = App(factory, server);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, RuleStagesPack.PipelineId);

        var runId = await StartAsync(app, fixture, "known");

        var artifacts = await ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking().Where(a => a.PipelineRunId == runId).ToListAsync(Ct));
        Assert.Equal("""{"slug":"known","price":0.50}""", Assert.Single(artifacts, a => a.Type == "doubled").Content);
        Assert.Contains("Will it rain?", Assert.Single(artifacts, a => a.Type == "fetched").Content, StringComparison.Ordinal);
        Assert.Equal("/markets/known", Assert.Single(server.Sent).Uri.AbsolutePath);
        var run = await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));
        Assert.Equal(GenericRunStatus.Completed, run.Status);
    }

    [Fact]
    public async Task FR517_an_official_data_source_not_found_fails_the_stage_with_MARKET_DATA_NOT_FOUND()
    {
        var server = new ScriptedToolTransport { Status = 404, Body = "{}" };
        await using var app = App(factory, server);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, RuleStagesPack.PipelineId);

        var runId = await StartAsync(app, fixture, "unknown");

        var failed = Assert.Single(await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Type == EngineJobTypes.StageRun && j.Status == JobStatus.Failed)
            .ToListAsync(Ct)));
        Assert.StartsWith("MARKET_DATA_NOT_FOUND", failed.LastError, StringComparison.Ordinal);
        Assert.Equal("source", (await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct))).CurrentStage);
    }
}
