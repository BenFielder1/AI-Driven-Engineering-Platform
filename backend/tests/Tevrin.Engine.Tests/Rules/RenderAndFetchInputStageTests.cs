using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Stages;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-618, FR-620 (1.1.0 M129) through <see cref="StageHandlerRunner"/>: a <c>render:</c> stage writes its Markdown
/// document (or fails with <c>RENDER_FAILED</c>); a follow-up computation that names a data source as an input fetches,
/// then computes: while the source says the market is open it waits (and asks again next time), and once closed it records
/// the resolution. Requests go to an in-process fake transport.
/// </summary>
public sealed class RenderAndFetchInputStageTests : IDisposable
{
    private const string Pipeline = """
        pipeline: fixture-m129-stages
        version: 1
        title: Fixture M129 stages
        trigger: { kind: manual }
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [report]

        artifacts:
          market:   { title: Market, format: json, approval: auto_lock, cascade: none, input: true }
          report:   { title: Report, format: markdown, approval: auto_lock, cascade: none }
          resolved: { title: Resolved, format: json, approval: auto_lock, cascade: none }

        statuses:
          working: { generic: active }

        stages:
          - id: report
            title: Report
            status: working
            render: market-report
            inputs: [market]
            output: report
          - id: resolve
            title: Resolve
            status: working
            compute: resolve
            inputs: [market]
            output: resolved

        followups:
          - { stage: resolve, every: 1d, for: 7d }
        """;

    private static readonly string[] Rules =
    [
        """
        key: market-report
        type: render
        inputs:
          market: { artifact: market }
        format: markdown
        template: |
          # {{ market.title }}
          {{#each market.prices as p}}
          - {{ p_index }}: {{ p }}
          {{/each}}
        """,
        """
        key: market-state
        type: fetch
        inputs:
          market: { artifact: market }
        base: https://markets.acme.test
        requests:
          - name: state
            path: /markets/{slug}
            params: { slug: market.slug }
            not_found: [404]
        shape:
          closed: state.closed
          resolution: state.resolution
        """,
        """
        key: resolve
        type: compute
        inputs:
          market: { artifact: market }
          state: { fetch: market-state }
        wait_when: 'state.closed != true'
        output:
          format: compact
          value:
            resolution: state.resolution
        """,
    ];

    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;
    private bool _closed;
    private readonly FetchRuleTests.FakeTransport _transport;

    public RenderAndFetchInputStageTests()
    {
        _transport = new((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath == "/markets/rain"
            ? new HttpToolResponse(200, "application/json",
                JsonSerializer.SerializeToUtf8Bytes(new { closed = _closed, resolution = _closed ? "yes" : null }), false)
            : new HttpToolResponse(404, "application/json", "{}"u8.ToArray(), false)));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddPipelineRegistry();
        services.AddPipelinePack(new FixturePack());
        services.AddScoped<IEngineDbContext, OfflineEngineDbContext>();
        services.AddStageHandlers();
        services.AddSingleton<IHttpToolTransport>(_transport);
        services.AddSingleton<IHostAddressResolver>(new FetchRuleTests.FakeResolver(ComputeFetchFixtures.PublicAddress));
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateAsyncScope();
        var registry = _provider.GetRequiredService<PipelineRegistry>();
        Assert.True(registry.IsValid, string.Join(" | ", registry.Errors.Select(e => e.Error.ToString())));
        Assert.True(registry.TryGet(FixturePack.PackId, out var loaded));
        Hash = loaded.Hash!;
    }

    private string Hash { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JobExecution Job = new(Guid.CreateVersion7(), "stage.work", "{}", null, 1);

    public void Dispose()
    {
        _scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _provider.Dispose();
    }

    private static FactBag Facts(string inputs)
    {
        using var document = JsonDocument.Parse(inputs);
        return FactBag.Empty.With(new StageJobFact(Job)).With(new DeclaredInputsFact(document.RootElement.Clone()));
    }

    private async Task<StageHandlerDispatch.Ran> RunAsync(string handler, string stage, FactBag facts)
    {
        var runner = _scope.ServiceProvider.GetRequiredService<StageHandlerRunner>();
        var dispatch = await runner.RunAsync(new StageHandlerRequest(Guid.CreateVersion7(), Guid.CreateVersion7(), Hash, handler, stage) { Facts = facts }, Ct);
        return Assert.IsType<StageHandlerDispatch.Ran>(dispatch);
    }

    [Fact]
    public async Task FR618_a_render_stage_writes_its_markdown_document()
    {
        var ran = await RunAsync("render:market-report", "report", Facts("""{ "market": { "title": "Rain *today*", "prices": [0.4, 0.5] } }"""));

        Assert.Equal(StageHandlerOutcome.Completed, ran.Result.Outcome);
        Assert.Equal("# Rain \\*today\\*\n- 0: 0.4\n- 1: 0.5\n", ran.Result.Output);
    }

    [Fact]
    public async Task FR618_a_render_stage_that_cant_be_filled_in_fails_with_RENDER_FAILED()
    {
        var ran = await RunAsync("render:market-report", "report", Facts("""{ "market": { "title": { "a": 1 }, "prices": [] } }"""));

        Assert.Equal((StageHandlerOutcome.Failed, EngineErrorCodes.RenderFailed), (ran.Result.Outcome, ran.Result.ErrorCode));
    }

    [Fact]
    public async Task FR620_a_follow_up_waits_while_the_source_says_the_market_is_open_and_asks_again_next_time()
    {
        const string Inputs = """{ "market": { "slug": "rain" } }""";

        var open = await RunAsync("compute:resolve", "resolve", Facts(Inputs));
        _closed = true;
        var closed = await RunAsync("compute:resolve", "resolve", Facts(Inputs));

        Assert.Equal((StageHandlerOutcome.Waiting, null), (open.Result.Outcome, open.Result.Output));
        Assert.Equal((StageHandlerOutcome.Completed, """{"resolution":"yes"}"""), (closed.Result.Outcome, closed.Result.Output));
        Assert.Equal(2, _transport.Sent.Count);
        Assert.All(_transport.Sent, s => Assert.Equal("/markets/rain", s.Uri.AbsolutePath));
    }

    [Fact]
    public async Task FR620_a_data_source_input_that_fails_fails_the_computation_with_its_error()
    {
        var ran = await RunAsync("compute:resolve", "resolve", Facts("""{ "market": { "slug": "unknown" } }"""));

        Assert.Equal((StageHandlerOutcome.Failed, EngineErrorCodes.FetchNotFound), (ran.Result.Outcome, ran.Result.ErrorCode));
        Assert.StartsWith("resolve input 'state': ", ran.Result.Message, StringComparison.Ordinal);
    }

    private sealed class FixturePack : IPipelinePack
    {
        public const string PackId = "fixture-m129-stages";

        public string Id => PackId;

        public void Register(IPackRegistry registry)
        {
            registry.AddDefinition(PackId + ".pipeline.yaml", Pipeline);
            foreach (var rule in Rules)
            {
                var key = rule.Split('\n')[0]["key: ".Length..].Trim();
                registry.AddRule(key + ".rule.yaml", rule);
            }
        }
    }
}
