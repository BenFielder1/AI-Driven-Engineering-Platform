using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Tools;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>A fake market source for the resolve check, the desk's one compiled handler (no network, SPEC §8).</summary>
internal sealed class FakeMarkets(Func<string, PredictionMarket> read) : IPredictionMarketSource
{
    public List<string> Requests { get; } = [];

    public Task<PredictionMarket> GetMarketAsync(string market, CancellationToken cancellationToken)
    {
        Requests.Add(market);
        return Task.FromResult(read(market));
    }
}

/// <summary>The run's artifacts (and start) the forecasting rules and the resolve check read.</summary>
internal sealed class FakeInputs(Dictionary<string, string> artifacts, DateTimeOffset? started = null) : IForecastingInputsSource
{
    /// <summary>The run's start, which a rule declaring <c>run</c> reads (<see cref="ForecastingRuleHarness"/>).</summary>
    public DateTimeOffset? Started => started;

    public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken) =>
        Task.FromResult(artifacts.GetValueOrDefault(artifactKey));
}

/// <summary>
/// FR-621 (1.1.0): fake Polymarket hosts for the data sources (no network, SPEC §8). Each Gamma path is answered from
/// <c>read</c>, as the old fake market source answered a reference: <c>/markets/slug/&lt;s&gt;</c> with the market
/// (<see cref="S.Gamma"/>), and <c>/events/slug/&lt;s&gt;</c> with an event of several markets; the other path is a 404. A
/// <see cref="PredictionMarketException"/> is a 404 (not found) or a 503 (unavailable). <see cref="Routes"/>, when set,
/// answers a path first (a recorded Gamma fixture). Every request's path is recorded.
/// </summary>
internal sealed class FakePolymarket(Func<string, PredictionMarket>? read = null) : IHttpToolTransport
{
    public ConcurrentQueue<string> Paths { get; } = new();

    public Dictionary<string, (int Status, string Body)> Routes { get; } = new(StringComparer.Ordinal);

    public Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var path = request.RequestUri!.AbsolutePath;
        Paths.Enqueue(path);
        if (Routes.TryGetValue(path, out var route))
        {
            return Answer(route.Status, route.Body);
        }

        if (read is null)
        {
            return Answer(404, """{ "error": "not found" }""");
        }

        var (status, body) = S.GammaAnswer(path, read, out _);
        return Answer(status, body);
    }

    private static Task<HttpToolResponse> Answer(int status, string body) =>
        Task.FromResult(new HttpToolResponse(status, "application/json", Encoding.UTF8.GetBytes(body), TooLarge: false));
}

/// <summary>FR-411, §4.93: the snapshot and price stages (1.1.0 FR-621: the <c>market-snapshot</c> and <c>market-price</c>
/// computations over the <c>polymarket-market</c> and <c>polymarket-price</c> data sources, run through
/// <see cref="ForecastingRuleHarness.FetchHandler"/> against fake Polymarket hosts), and the <c>forecasting.market-open</c>
/// veto (O1–O3), since 1.0.0 the <c>market-open</c> rule (FR-518).</summary>
public class MarketSnapshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Started = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static StageHandlerContext Handler(string stage) => new(Guid.CreateVersion7(), Guid.CreateVersion7(), stage, FactBag.Empty);

    private static GuardContext Guard() => new(Guid.CreateVersion7(), Guid.CreateVersion7(), "snapshot", ApprovalMode.Autonomous, FactBag.Empty);

    private static IReadOnlyList<string> Open(PredictionMarket market) =>
        ForecastingRuleHarness.MarketOpen(S.MarketJson(market), Started);

    private static Task<StageHandlerResult> SnapshotAsync(Dictionary<string, string> run, FakePolymarket hosts) =>
        ForecastingRuleHarness.FetchHandler(ForecastingRules.MarketSnapshot, new FakeInputs(run), hosts, Started).ExecuteAsync(Handler("snapshot"), Ct);

    private static Task<StageHandlerResult> PriceAsync(Dictionary<string, string> run, FakePolymarket hosts, DateTimeOffset? now = null) =>
        ForecastingRuleHarness.FetchHandler(ForecastingRules.MarketPrice, new FakeInputs(run), hosts, now ?? Started).ExecuteAsync(Handler("price"), Ct);

    [Fact]
    public void FR411_an_open_binary_market_ending_later_passes()
    {
        Assert.Empty(Open(S.Market(endDate: Started.AddDays(30))));
        Assert.Empty(Open(S.Market(endDate: Started.AddHours(24).AddMinutes(1))));
        Assert.Empty(Open(S.Market() with { EndDate = null }));
    }

    [Fact]
    public void FR411_O1_a_closed_market_is_vetoed()
    {
        Assert.Equal([$"O1: market {S.Slug} is closed"], Open(S.Market(closed: true)));
    }

    [Fact]
    public void FR411_O2_outcomes_other_than_yes_and_no_and_an_event_with_several_markets_are_vetoed()
    {
        Assert.Equal(
            [$"O2: market {S.Slug} has outcomes [Up, Down], not [Yes, No]"],
            Open(S.Market(outcomes: ["Up", "Down"])));
        Assert.Equal([$"O2: market {S.Slug} has outcomes [No, Yes], not [Yes, No]"], Open(S.Market(outcomes: ["No", "Yes"])));
        Assert.Equal([$"O2: event {S.EventSlug} has 4 markets; give a market slug"], Open(S.Event(4)));
    }

    [Fact]
    public void FR411_O3_a_market_ending_within_24_hours_of_the_run_start_is_vetoed()
    {
        Assert.Equal(
            [$"O3: market {S.Slug} ends 2026-12-02T10:00:00Z, within 24 hours of the run's start"],
            Open(S.Market(endDate: Started.AddHours(24))));
        Assert.Single(Open(S.Market(endDate: Started.AddDays(-3))));
    }

    /// <summary>§4.93 doesn't say what O3 does without an end date: it can't be within 24 hours, so O3 passes (the guide
    /// says so), and the stored market has <c>endDate: null</c>.</summary>
    [Fact]
    public async Task FR411_O3_passes_a_market_with_no_end_date()
    {
        var market = S.Market() with { EndDate = null };
        var snapshot = await SnapshotAsync(new() { [ForecastingArtifacts.ForecastRequest] = S.Request() }, new FakePolymarket(_ => market));

        Assert.Equal(S.MarketJson(market), snapshot.Output);
        Assert.Contains("\"endDate\":null", snapshot.Output, StringComparison.Ordinal);
        Assert.Null(MarketSnapshot.Read(snapshot.Output).EndDate);
        Assert.Empty(Open(market));
        Assert.Equal([$"O1: market {S.Slug} is closed"], Open(market with { Closed = true }));
    }

    [Fact]
    public async Task FR409_market_holds_no_price_and_market_price_holds_the_yes_price()
    {
        var hosts = new FakePolymarket(_ => S.Market());
        var run = new Dictionary<string, string> { [ForecastingArtifacts.ForecastRequest] = S.Request() };
        var market = (await SnapshotAsync(run, hosts)).Output!;
        run[ForecastingArtifacts.Market] = market;
        var price = (await PriceAsync(run, hosts, Started.AddMilliseconds(250))).Output;

        Assert.DoesNotContain("0.48", market, StringComparison.Ordinal);
        Assert.DoesNotContain("125000", market, StringComparison.Ordinal);
        Assert.Contains("\"rules\":\"This market resolves Yes if the Met Office records rain", market, StringComparison.Ordinal);
        Assert.Equal("""{"yesPrice":0.48,"volume":125000.5,"fetchedAt":"2026-12-01T10:00:00Z"}""", price);
        Assert.Equal(S.PriceJson(S.Market(), Started), price);
    }

    [Fact]
    public async Task FR411_the_snapshot_reads_the_requested_market_and_the_veto_ends_a_closed_one()
    {
        var hosts = new FakePolymarket(_ => S.Market(closed: true));
        var run = new Dictionary<string, string> { [ForecastingArtifacts.ForecastRequest] = S.Request("https://polymarket.com/market/" + S.Slug) };

        var snapshot = await SnapshotAsync(run, hosts);
        Assert.Equal(StageHandlerOutcome.Completed, snapshot.Outcome);
        Assert.Equal(S.MarketJson(S.Market(closed: true)), snapshot.Output);
        Assert.Equal(["/markets/slug/" + S.Slug], hosts.Paths);

        run[ForecastingArtifacts.Market] = snapshot.Output!;
        var veto = await ForecastingRuleHarness.Guard(ForecastingRules.MarketOpen, new FakeInputs(run, Started)).EvaluateAsync(Guard(), Ct);
        Assert.Equal([$"O1: market {S.Slug} is closed"], veto.Reasons);
        Assert.Equal(
            ["forecasting.market-open: the run's start couldn't be read."],
            (await ForecastingRuleHarness.Guard(ForecastingRules.MarketOpen, new FakeInputs(run)).EvaluateAsync(Guard(), Ct)).Reasons);
    }

    [Fact]
    public async Task FR411_the_price_stage_reads_the_snapshot_slug_once_and_stores_the_yes_price()
    {
        var hosts = new FakePolymarket(_ => S.Market());
        var run = new Dictionary<string, string>
        {
            [ForecastingArtifacts.ForecastRequest] = S.Request("https://polymarket.com/event/london-weather"),
            [ForecastingArtifacts.Market] = S.MarketJson(S.Market()),
        };

        var price = await PriceAsync(run, hosts);

        Assert.Equal(StageHandlerOutcome.Completed, price.Outcome);
        Assert.Equal(0.48m, MarketPrice.Read(price.Output).YesPrice);
        Assert.Equal(["/markets/slug/" + S.Slug], hosts.Paths);
    }

    /// <summary>FR-621: the codes are kept (the data sources' <c>error_codes</c>); the message is the data source's own
    /// (which request found nothing, or why the host was unavailable), not the adapter's.</summary>
    [Theory]
    [InlineData(MarketDataErrorCodes.NotFound)]
    [InlineData(MarketDataErrorCodes.Unavailable)]
    public async Task FR408_FR411_a_market_data_failure_fails_the_stage_with_its_code(string code)
    {
        var hosts = new FakePolymarket(_ => throw new PredictionMarketException(code, "Polymarket said no."));
        var run = new Dictionary<string, string> { [ForecastingArtifacts.ForecastRequest] = S.Request() };

        var snapshot = await SnapshotAsync(run, hosts);
        var price = await PriceAsync(run, hosts);

        Assert.Equal((StageHandlerOutcome.Failed, code), (snapshot.Outcome, snapshot.ErrorCode));
        Assert.StartsWith("market-snapshot input 'source': Data source 'polymarket-market' request 'found'", snapshot.Message, StringComparison.Ordinal);
        Assert.Equal((StageHandlerOutcome.Failed, code), (price.Outcome, price.ErrorCode));
    }

    /// <summary>FR-621: a run with no request, or a request that names no market (blank once trimmed), fails with
    /// <c>VALIDATION</c> before any request, as 0.9.0's handlers did: the data sources refuse a <c>..</c> slug (§4.120).
    /// Only the message's wording differs. In a run the snapshot stage waits for its required input instead.</summary>
    [Fact]
    public async Task FR411_a_missing_request_fails_with_validation()
    {
        var hosts = new FakePolymarket(_ => S.Market());

        var failed = await SnapshotAsync([], hosts);
        var blank = await SnapshotAsync(new() { [ForecastingArtifacts.ForecastRequest] = S.Request("   ") }, hosts);
        var price = await PriceAsync([], hosts);

        Assert.Equal((StageHandlerOutcome.Failed, EngineErrorCodes.Validation), (failed.Outcome, failed.ErrorCode));
        Assert.Equal((StageHandlerOutcome.Failed, EngineErrorCodes.Validation), (blank.Outcome, blank.ErrorCode));
        Assert.Equal((StageHandlerOutcome.Failed, EngineErrorCodes.Validation), (price.Outcome, price.ErrorCode));
        Assert.Contains("params.slug", failed.Message, StringComparison.Ordinal);
        Assert.Empty(hosts.Paths);
    }
}
