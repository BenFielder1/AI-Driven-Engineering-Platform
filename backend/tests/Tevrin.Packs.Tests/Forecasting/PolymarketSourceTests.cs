using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.MarketData;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>
/// FR-408, FR-411 (1.1.0 FR-621, relaxed parity): the Polymarket adapter's cases (<c>PolymarketMarketSourceTests</c>, on the
/// same recorded-shape Gamma fixtures), run through the <c>market-snapshot</c> and <c>market-price</c> computations and
/// their data sources against fake hosts. Each gives 0.9.0's artifact (<see cref="S.MarketJson"/>, the snapshot 0.9.0
/// wrote from the adapter's market) or 0.9.0's failure code (the data sources' <c>fail_when</c> lists, FR-620, in 0.9.0's
/// order). Request counts may differ (rule 2 doesn't count requests): a
/// reference that isn't a slug or URL sends one request for <c>-</c> (and its fallback) before it fails, and a market or
/// event URL no market has asks again where it asked (a fallback can't be skipped).
/// </summary>
public class PolymarketSourceTests
{
    private const string Slug = "will-it-rain-in-london-on-friday";

    private const string Rules = "This market resolves Yes if the Met Office records rain at Heathrow on Friday. Otherwise it resolves No.";

    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset End = new(2031, 6, 30, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Gamma", name + ".json"));

    private static FakePolymarket Hosts(params (string Path, string Fixture)[] routes)
    {
        var hosts = new FakePolymarket();
        foreach (var (path, fixture) in routes)
        {
            hosts.Routes[path] = (200, Fixture(fixture));
        }

        return hosts;
    }

    /// <summary>The market the adapter maps <c>polymarket-market-open</c> to.</summary>
    private static PredictionMarket Open() =>
        new(Slug, "Will it rain in London on Friday?", Rules, End, ["Yes", "No"], 0.48m, 125000.5m, false, null);

    private static Task<StageHandlerResult> SnapshotAsync(FakePolymarket hosts, string market) =>
        ForecastingRuleHarness.FetchHandler(ForecastingRules.MarketSnapshot, new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = S.Request(market) }), hosts, Now)
            .ExecuteAsync(new StageHandlerContext(Guid.CreateVersion7(), Guid.CreateVersion7(), "snapshot", FactBag.Empty), Ct);

    private static Task<StageHandlerResult> PriceAsync(FakePolymarket hosts, string market) =>
        ForecastingRuleHarness.FetchHandler(ForecastingRules.MarketPrice, new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = S.Request(market) }), hosts, Now)
            .ExecuteAsync(new StageHandlerContext(Guid.CreateVersion7(), Guid.CreateVersion7(), "price", FactBag.Empty), Ct);

    [Fact]
    public async Task FR408_FR621_maps_the_market_fields_from_the_fixture()
    {
        var hosts = Hosts(("/markets/slug/" + Slug, "polymarket-market-open"));

        var snapshot = await SnapshotAsync(hosts, Slug);
        var price = await PriceAsync(hosts, Slug);

        Assert.Equal(S.MarketJson(Open()), snapshot.Output);
        Assert.Equal(S.PriceJson(Open(), Now), price.Output);
    }

    [Fact]
    public async Task FR408_FR621_the_slug_an_event_url_and_a_market_url_map_to_the_same_market()
    {
        var hosts = Hosts(("/markets/slug/" + Slug, "polymarket-market-open"), ("/events/slug/london-rain-friday", "polymarket-event-one-market"));

        var bySlug = await SnapshotAsync(hosts, Slug);
        var byMarketUrl = await SnapshotAsync(hosts, "https://polymarket.com/market/" + Slug);
        var byEventUrl = await SnapshotAsync(hosts, "polymarket.com/event/london-rain-friday");
        var byEventMarketUrl = await SnapshotAsync(hosts, $"https://www.polymarket.com/event/london-rain-friday/{Slug}?tid=1");

        Assert.Equal(S.MarketJson(Open()), bySlug.Output);
        Assert.Equal(S.MarketJson(Open()), byMarketUrl.Output);
        Assert.Equal(S.MarketJson(Open() with { EventSlug = "london-rain-friday", EventMarkets = 1 }), byEventUrl.Output);
        Assert.Equal(S.MarketJson(Open() with { EventSlug = "london-rain-friday" }), byEventMarketUrl.Output);
        Assert.Equal(["/markets/slug/" + Slug, "/markets/slug/" + Slug, "/events/slug/london-rain-friday", "/markets/slug/" + Slug], hosts.Paths);
    }

    [Fact]
    public async Task FR408_FR621_an_event_with_several_markets_is_stored_as_the_event_for_the_O2_veto()
    {
        var hosts = Hosts(("/events/slug/london-weather", "polymarket-event-four-markets"));
        var expected = S.MarketJson(new PredictionMarket(
            "london-weather", "London weather this week", "Questions about London's weather this week.", End, [], null, null, false, null)
        {
            EventSlug = "london-weather",
            EventMarkets = 4,
        });

        var byUrl = await SnapshotAsync(hosts, "https://polymarket.com/event/london-weather");
        var bySlug = await SnapshotAsync(hosts, "london-weather");

        Assert.Equal((expected, expected), (byUrl.Output, bySlug.Output));
        Assert.Equal(["/events/slug/london-weather", "/markets/slug/london-weather", "/events/slug/london-weather"], hosts.Paths);
        Assert.Equal(["O2: event london-weather has 4 markets; give a market slug"], ForecastingRuleHarness.MarketOpen(byUrl.Output!, DateTimeOffset.UnixEpoch));
    }

    [Theory]
    [InlineData("polymarket-market-resolved-yes", MarketResolution.Yes)]
    [InlineData("polymarket-market-resolved-no", MarketResolution.No)]
    [InlineData("polymarket-market-resolved-void", MarketResolution.Void)]
    [InlineData("polymarket-market-closed-pending", null)]
    [InlineData("polymarket-market-open", null)]
    public async Task FR408_FR621_the_resolution_comes_from_the_settled_prices_of_a_closed_market(string fixture, MarketResolution? expected)
    {
        var snapshot = await SnapshotAsync(Hosts(("/markets/slug/" + Slug, fixture)), Slug);

        var closed = fixture != "polymarket-market-open";
        Assert.Equal(S.MarketJson(Open() with { Closed = closed, Resolution = expected }), snapshot.Output);
    }

    [Fact]
    public async Task FR408_FR621_a_multi_outcome_market_keeps_its_outcomes_and_has_no_yes_price()
    {
        var hosts = Hosts(("/markets/slug/which-london-borough-is-wettest", "polymarket-market-multi-outcome"));

        var snapshot = await SnapshotAsync(hosts, "which-london-borough-is-wettest");
        var price = await PriceAsync(hosts, "which-london-borough-is-wettest");

        Assert.Contains("\"outcomes\":[\"Camden\",\"Hackney\",\"Lambeth\"]", snapshot.Output, StringComparison.Ordinal);
        Assert.Equal((StageHandlerOutcome.Failed, EngineErrorCodes.Validation), (price.Outcome, price.ErrorCode));
        Assert.Equal("forecasting.market-price: market which-london-borough-is-wettest has no Yes price.", price.Message);
    }

    [Fact]
    public async Task FR408_FR621_a_404_gives_market_data_not_found()
    {
        var hosts = new FakePolymarket();

        var bare = await SnapshotAsync(hosts, "no-such-market");
        var url = await SnapshotAsync(hosts, "https://polymarket.com/market/no-such-market");

        Assert.Equal((MarketDataErrorCodes.NotFound, MarketDataErrorCodes.NotFound), (bare.ErrorCode, url.ErrorCode));
        Assert.Equal(
            ["/markets/slug/no-such-market", "/events/slug/no-such-market", "/markets/slug/no-such-market", "/markets/slug/no-such-market"],
            hosts.Paths);
    }

    [Theory]
    [InlineData("https://example.com/market/" + Slug)]
    [InlineData("https://polymarket.com/profile/someone")]
    [InlineData("Will it rain?")]
    public async Task FR408_FR621_anything_but_a_slug_or_a_polymarket_url_is_not_found(string market)
    {
        var missing = new FakePolymarket();
        var answering = Hosts(("/markets/slug/-", "polymarket-market-open"));

        var notFound = await SnapshotAsync(missing, market);
        var answered = await SnapshotAsync(answering, market);

        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.NotFound), (notFound.Outcome, notFound.ErrorCode));
        Assert.All(missing.Paths, p => Assert.Equal("/markets/slug/-", p));
        // Even when a host answers the placeholder request, fail_when keeps the reference not found.
        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.NotFound), (answered.Outcome, answered.ErrorCode));
        Assert.EndsWith("isn't a Polymarket market slug or a polymarket.com market or event URL.", answered.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR408_FR621_an_event_with_no_market_is_not_found()
    {
        var hosts = new FakePolymarket();
        hosts.Routes["/events/slug/empty-event"] = (200, """{ "slug": "empty-event", "title": "Nothing", "markets": [] }""");

        var snapshot = await SnapshotAsync(hosts, "https://polymarket.com/event/empty-event");

        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.NotFound), (snapshot.Outcome, snapshot.ErrorCode));
        Assert.EndsWith("Polymarket has no market or event 'https://polymarket.com/event/empty-event' with a market.", snapshot.Message, StringComparison.Ordinal);
    }

    /// <summary>FR-408 (0.9.0: an event with no markets list is one with no market): a bare slug no market has whose event
    /// answers without <c>markets</c>, or with a <c>markets</c> that isn't a list, is not found.</summary>
    [Theory]
    [InlineData("""{ "slug": "empty-event", "title": "Nothing" }""")]
    [InlineData("""{ "slug": "empty-event", "title": "Nothing", "markets": { "a": 1 } }""")]
    public async Task FR408_FR621_a_bare_slug_whose_event_has_no_markets_list_is_not_found(string body)
    {
        var hosts = new FakePolymarket();
        hosts.Routes["/events/slug/empty-event"] = (200, body);

        var snapshot = await SnapshotAsync(hosts, "empty-event");

        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.NotFound), (snapshot.Outcome, snapshot.ErrorCode));
        Assert.Equal(["/markets/slug/empty-event", "/events/slug/empty-event"], hosts.Paths);
    }

    [Theory]
    [InlineData(503)]
    [InlineData(403)]
    [InlineData(429)]
    public async Task FR408_FR621_other_failures_and_a_body_that_isnt_json_are_unavailable(int status)
    {
        var failing = new FakePolymarket();
        failing.Routes["/markets/slug/" + Slug] = (status, "{}");
        var garbled = new FakePolymarket();
        garbled.Routes["/markets/slug/" + Slug] = (200, "<html>");

        var failed = await SnapshotAsync(failing, Slug);
        var unreadable = await SnapshotAsync(garbled, Slug);

        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.Unavailable), (failed.Outcome, failed.ErrorCode));
        Assert.Equal(status >= 500 ? 3 : 1, failing.Paths.Count);
        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.Unavailable), (unreadable.Outcome, unreadable.ErrorCode));
    }

    /// <summary>FR-408, FR-620, FR-621: an answer whose shape can't be read is <c>MARKET_DATA_UNAVAILABLE</c>, as 0.9.0's,
    /// with 0.9.0's problem (a top-level answer that isn't an object reads "the answer", not "the market" or "the event"),
    /// checked in 0.9.0's order (an event with no slug before its markets are counted).</summary>
    [Theory]
    [InlineData("""["not", "an", "object"]""", "the answer isn't a JSON object.")]
    [InlineData("""{ "question": "q" }""", "the market has no slug.")]
    [InlineData("""{ "slug": "s", "outcomes": "Yes and No" }""", "the market's outcomes isn't a JSON array.")]
    [InlineData("""{ "slug": "s", "outcomes": ["Yes", "No"], "outcomePrices": { "Yes": 1 } }""", "the market's outcomePrices isn't a JSON array.")]
    [InlineData("""{ "slug": "s", "outcomes": null }""", "the market's outcomes isn't a JSON array.")]
    public async Task FR408_FR621_an_answer_that_cant_be_read_fails_the_stage(string body, string problem)
    {
        var hosts = new FakePolymarket();
        hosts.Routes["/markets/slug/" + Slug] = (200, body);

        var snapshot = await SnapshotAsync(hosts, Slug);
        var price = await PriceAsync(hosts, Slug);

        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.Unavailable), (snapshot.Outcome, snapshot.ErrorCode));
        Assert.EndsWith("Polymarket's answer couldn't be read: " + problem, snapshot.Message, StringComparison.Ordinal);
        Assert.Equal((StageHandlerOutcome.Failed, MarketDataErrorCodes.Unavailable), (price.Outcome, price.ErrorCode));
    }

    /// <summary>FR-408, FR-620: an event's answer is read in 0.9.0's order: not an object or no slug is unavailable (even
    /// with no markets), then no market is not found, then its only market is read as a market.</summary>
    [Theory]
    [InlineData("""[1, 2]""", "MARKET_DATA_UNAVAILABLE", "the answer isn't a JSON object.")]
    [InlineData("""{ "title": "t", "markets": [] }""", "MARKET_DATA_UNAVAILABLE", "the event has no slug.")]
    [InlineData("""{ "slug": "e", "markets": [] }""", "MARKET_DATA_NOT_FOUND", "with a market.")]
    [InlineData("""{ "slug": "e", "markets": [{ "question": "q" }] }""", "MARKET_DATA_UNAVAILABLE", "the market has no slug.")]
    [InlineData("""{ "slug": "e", "markets": ["text"] }""", "MARKET_DATA_UNAVAILABLE", "the market isn't a JSON object.")]
    public async Task FR408_FR620_an_event_is_read_in_the_0_9_0_order(string body, string code, string ending)
    {
        var hosts = new FakePolymarket();
        hosts.Routes["/events/slug/e"] = (200, body);

        var snapshot = await SnapshotAsync(hosts, "https://polymarket.com/event/e");

        Assert.Equal((StageHandlerOutcome.Failed, code), (snapshot.Outcome, snapshot.ErrorCode));
        Assert.EndsWith(ending, snapshot.Message, StringComparison.Ordinal);
    }

    /// <summary>FR-621: the end date is written in UTC to the second, as 0.9.0's adapter wrote it (an offset moved to UTC,
    /// none read as UTC), from <c>endDate</c> or else <c>endDateIso</c> (a date alone is its midnight); one that isn't an
    /// ISO 8601 date is left out.</summary>
    [Theory]
    [InlineData("\"endDate\": \"2031-06-30T12:00:00.000Z\"", "2031-06-30T12:00:00Z")]
    [InlineData("\"endDate\": \"2031-06-30T12:00:00+00:00\"", "2031-06-30T12:00:00Z")]
    [InlineData("\"endDate\": \"2031-07-01T02:30:15.25+05:00\"", "2031-06-30T21:30:15Z")]
    [InlineData("\"endDate\": \"2031-06-30T20:15:00-04:30\"", "2031-07-01T00:45:00Z")]
    [InlineData("\"endDate\": \"2031-12-31T23:00:00-01:00\"", "2032-01-01T00:00:00Z")]
    [InlineData("\"endDate\": \"2031-06-30 12:00:00Z\"", "2031-06-30T12:00:00Z")]
    [InlineData("\"endDate\": \"2031-06-30T12:00\"", "2031-06-30T12:00:00Z")]
    [InlineData("\"endDate\": \"soon\", \"endDateIso\": \"2031-06-30\"", "2031-06-30T00:00:00Z")]
    [InlineData("\"endDate\": null", null)]
    public async Task FR411_FR621_the_end_date_is_utc_to_the_second(string field, string? expected)
    {
        var hosts = new FakePolymarket();
        hosts.Routes["/markets/slug/" + Slug] = (200, $$"""{ "slug": "{{Slug}}", {{field}}, "outcomes": "[\"Yes\", \"No\"]", "outcomePrices": "[\"0.5\", \"0.5\"]" }""");

        var snapshot = await SnapshotAsync(hosts, Slug);

        Assert.Equal(expected, MarketSnapshot.Read(snapshot.Output).EndDate is { } end ? end.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) : null);
        Assert.Contains(expected is null ? "\"endDate\":null" : $"\"endDate\":\"{expected}\"", snapshot.Output, StringComparison.Ordinal);
    }
}
