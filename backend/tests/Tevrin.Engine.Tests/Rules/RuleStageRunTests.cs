using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Runtime.Stages;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-515, FR-516, FR-517 (1.0.0 M95): <c>compute:</c> and <c>fetch:</c> stages through <see cref="StageHandlerRunner"/>,
/// with an official pack's rule files: a computation in a handler stage (two stages naming one rule, each run on its own
/// stage), a follow-up computation that waits and then records its outcomes once (skipping a metric the run already
/// scored), a computation in a map item, and a data source against a fake transport whose official <c>error_codes</c> map
/// "not found" to <c>MARKET_DATA_NOT_FOUND</c>. The run driver's own paths (the inputs a rule declares, the stored artefact)
/// are covered by the integration tests.
/// </summary>
public sealed class RuleStageRunTests : IDisposable
{
    private const string Pipeline = """
        pipeline: fixture-rule-stages
        version: 1
        title: Fixture rule stages
        trigger: { kind: manual }
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [first]

        artifacts:
          market:  { title: Market, format: json, approval: auto_lock, cascade: none, input: true }
          lines:   { title: Lines, format: json, approval: auto_lock, cascade: none, input: true }
          doubled: { title: Doubled, format: json, approval: auto_lock, cascade: none }
          again:   { title: Again, format: json, approval: auto_lock, cascade: none }
          tagged:  { title: Tagged, format: json, approval: auto_lock, cascade: none }
          fetched: { title: Fetched, format: json, approval: auto_lock, cascade: none }
          settled: { title: Settled, format: json, approval: auto_lock, cascade: none }

        statuses:
          working: { generic: active }

        stages:
          - id: first
            title: First
            status: working
            compute: double
            inputs: [market]
            output: doubled
          - id: second
            title: Second
            status: working
            compute: double
            inputs: [market]
            output: again
          - id: tag
            title: Tag
            status: working
            inputs: [lines]
            output: tagged
            map: { over: lines.items, compute: tag-line, max_parallel: 2, max_items: 10, on_item_failure: skip, max_failed: 1 }
          - id: source
            title: Source
            status: working
            fetch: market-source
            inputs: [market]
            output: fetched
          - id: settle
            title: Settle
            status: working
            compute: settle
            inputs: [market]
            output: settled

        followups:
          - { stage: settle, every: 1d, for: 3d }

        outcomes:
          - metric: brier
            title: Brier
            kind: number
            target: { stage: first }
          - metric: hit
            title: Hit
            kind: number
            target: { stage: first }
        """;

    private static readonly string[] Rules =
    [
        "key: double\ntype: compute\ninputs:\n  market: { artifact: market }\noutput:\n  format: compact\n  value:\n    price: 'market.price * 2'\n",
        "key: tag-line\ntype: compute\noutput:\n  format: compact\n  value:\n    index: index\n    line: item\n",
        """
        key: settle
        type: compute
        inputs:
          market: { artifact: market }
        wait_when: 'market.closed != true'
        output:
          format: compact
          value:
            resolution: market.resolution
        outcomes:
          - { metric: brier, value: 'market.price * market.price' }
          - { metric: hit, value: 'market.resolution == "yes" ? 1 : 0' }
        """,
        """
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
        """,
    ];

    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;
    private readonly FetchRuleTests.FakeTransport _transport = new((request, _) => Task.FromResult(
        request.RequestUri!.AbsolutePath == "/markets/known"
            ? new HttpToolResponse(200, "application/json", """{ "slug": "known" }"""u8.ToArray(), false)
            : new HttpToolResponse(404, "application/json", "{}"u8.ToArray(), false)));

    public RuleStageRunTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddPipelineRegistry();
        services.AddPipelinePack(new RulesPack());
        services.AddScoped<IEngineDbContext, OfflineEngineDbContext>();
        services.AddStageHandlers();
        services.AddSingleton<IHttpToolTransport>(_transport);
        services.AddSingleton<IHostAddressResolver>(new FetchRuleTests.FakeResolver(ComputeFetchFixtures.PublicAddress));
        services.AddSingleton(new OfficialSecretFallback(RulesPack.PackId, "BASE_URL", "Unused:Key", "https://markets.acme.test"));
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateAsyncScope();
        var registry = _provider.GetRequiredService<PipelineRegistry>();
        Assert.True(registry.IsValid, string.Join(" | ", registry.Errors.Select(e => e.Error.ToString())));
        Assert.True(registry.TryGet(RulesPack.PackId, out var loaded));
        Hash = loaded.Hash!;
    }

    private string Hash { get; }

    private StageHandlerRunner Runner => _scope.ServiceProvider.GetRequiredService<StageHandlerRunner>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JobExecution Job = new(Guid.CreateVersion7(), "stage.work", "{}", null, 1);

    public void Dispose()
    {
        _scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _provider.Dispose();
    }

    private static DeclaredInputsFact Inputs(string json)
    {
        using var document = JsonDocument.Parse(json);
        return new DeclaredInputsFact(document.RootElement.Clone());
    }

    private static FactBag Facts() => FactBag.Empty.With(new StageJobFact(Job));

    private async Task<StageHandlerDispatch.Ran> RunAsync(string handler, string stage, FactBag facts)
    {
        var dispatch = await Runner.RunAsync(new StageHandlerRequest(Guid.CreateVersion7(), Guid.CreateVersion7(), Hash, handler, stage) { Facts = facts }, Ct);
        return Assert.IsType<StageHandlerDispatch.Ran>(dispatch);
    }

    [Fact]
    public async Task FR515_a_compute_stage_writes_its_output_and_two_stages_may_name_the_same_rule()
    {
        var first = await RunAsync("compute:double", "first", Facts().With(Inputs("""{ "market": { "price": 0.25 } }""")));
        var second = await RunAsync("compute:double", "second", Facts().With(Inputs("""{ "market": { "price": 0.5 } }""")));

        Assert.Equal(("first", StageHandlerOutcome.Completed, """{"price":0.50}"""), (first.StageId, first.Result.Outcome, first.Result.Output));
        Assert.Equal(("second", """{"price":1.0}"""), (second.StageId, second.Result.Output));
    }

    [Fact]
    public async Task FR515_a_follow_up_computation_waits_then_records_its_outcomes_once_skipping_a_scored_metric()
    {
        var waiting = await RunAsync("compute:settle", "settle", Facts().With(Inputs("""{ "market": { "closed": false, "price": 0.5 } }""")).With(new OutcomesFact([])));
        var settled = await RunAsync("compute:settle", "settle",
            Facts().With(Inputs("""{ "market": { "closed": true, "price": 0.5, "resolution": "yes" } }""")).With(new OutcomesFact([new CurrentOutcome("brier", null, 0.25, 0.75)])));

        Assert.Equal((StageHandlerOutcome.Waiting, null, 0), (waiting.Result.Outcome, waiting.Result.Output, waiting.Result.Outcomes.Count));
        Assert.Equal(StageHandlerOutcome.Completed, settled.Result.Outcome);
        Assert.Equal([("hit", 1.0)], settled.Result.Outcomes.Select(o => (o.Metric, o.Value)));
    }

    [Fact]
    public async Task FR515_a_map_item_computation_reads_item_and_index()
    {
        var ran = await RunAsync("compute:tag-line", "tag", Facts().With(new MapItemFact(2, "\"third\"")));

        Assert.Equal("""{"index":2,"line":"third"}""", ran.Result.Output);
    }

    [Fact]
    public async Task FR516_FR517_a_fetch_stage_completes_and_an_official_not_found_is_MARKET_DATA_NOT_FOUND()
    {
        var found = await RunAsync("fetch:market-source", "source", Facts().With(Inputs("""{ "market": { "slug": "known" } }""")));
        var missing = await RunAsync("fetch:market-source", "source", Facts().With(Inputs("""{ "market": { "slug": "unknown" } }""")));

        Assert.Equal(StageHandlerOutcome.Completed, found.Result.Outcome);
        Assert.Contains("\"slug\": \"known\"", found.Result.Output, StringComparison.Ordinal);
        Assert.Equal((StageHandlerOutcome.Failed, "MARKET_DATA_NOT_FOUND"), (missing.Result.Outcome, missing.Result.ErrorCode));
        Assert.All(_transport.Sent, s => Assert.Equal("markets.acme.test", s.Uri.Host));
    }

    [Fact]
    public async Task FR516_an_unexpected_transport_failure_is_a_permanent_stage_error_not_a_retried_job()
    {
        var throwing = new FetchRuleTests.FakeTransport((_, _) => throw new InvalidOperationException("boom"));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddPipelineRegistry();
        services.AddPipelinePack(new RulesPack());
        services.AddScoped<IEngineDbContext, OfflineEngineDbContext>();
        services.AddStageHandlers();
        services.AddSingleton<IHttpToolTransport>(throwing);
        services.AddSingleton<IHostAddressResolver>(new FetchRuleTests.FakeResolver(ComputeFetchFixtures.PublicAddress));
        services.AddSingleton(new OfficialSecretFallback(RulesPack.PackId, "BASE_URL", "Unused:Key", "https://markets.acme.test"));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var request = new StageHandlerRequest(Guid.CreateVersion7(), Guid.CreateVersion7(), Hash, "fetch:market-source", "source")
        {
            Facts = FactBag.Empty.With(new StageJobFact(Job)).With(Inputs("""{ "market": { "slug": "known" } }""")),
        };

        var ran = Assert.IsType<StageHandlerDispatch.Ran>(await scope.ServiceProvider.GetRequiredService<StageHandlerRunner>().RunAsync(request, Ct));

        Assert.Equal((StageHandlerOutcome.Failed, "MARKET_DATA_UNAVAILABLE"), (ran.Result.Outcome, ran.Result.ErrorCode));
        Assert.DoesNotContain("boom", ran.Result.Message ?? string.Empty, StringComparison.Ordinal);
    }

    private sealed class RulesPack : IPipelinePack
    {
        public const string PackId = "fixture-rule-stages";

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
