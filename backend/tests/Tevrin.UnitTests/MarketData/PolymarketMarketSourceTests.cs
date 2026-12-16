using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Infrastructure.MarketData.Polymarket;
using Tevrin.Packs.Forecasting;

namespace Tevrin.UnitTests.MarketData;

/// <summary>
/// FR-408: the Polymarket adapter on recorded-shape Gamma JSON fixtures (<c>MarketData/Fixtures</c>), through a fake
/// <see cref="HttpMessageHandler"/>. No test calls the real API.
/// </summary>
public class PolymarketMarketSourceTests
{
    private const string Slug = "will-it-rain-in-london-on-friday";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MarketData", "Fixtures", name + ".json"));

    /// <summary>Answers each path from <see cref="Routes"/> (404 otherwise), or with the next of <see cref="Sequence"/>;
    /// records every request.</summary>
    private sealed class FakeGamma : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Status, string Body)> Routes { get; } = new(StringComparer.Ordinal);

        public Queue<HttpStatusCode> Sequence { get; } = new();

        public List<HttpRequestMessage> Requests { get; } = [];

        public bool Hang { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (Sequence.TryDequeue(out var status))
            {
                return new HttpResponseMessage(status) { Content = new StringContent("{}") };
            }

            return Routes.TryGetValue(request.RequestUri!.AbsolutePath, out var route)
                ? new HttpResponseMessage(route.Status) { Content = new StringContent(route.Body, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{ "error": "not found" }""") };
        }
    }

    private static readonly PolymarketLimits Fast = PolymarketLimits.Default with { AttemptTimeout = TimeSpan.FromMilliseconds(200), RetryDelay = TimeSpan.Zero };

    private static PolymarketMarketSource Source(FakeGamma gamma, string baseUrl = "https://gamma.test", PolymarketLimits? limits = null) =>
        new(new HttpClient(gamma), Options.Create(new PolymarketOptions { BaseUrl = baseUrl }), limits ?? Fast, NullLogger<PolymarketMarketSource>.Instance);

    private static FakeGamma Gamma(params (string Path, string Fixture)[] routes)
    {
        var gamma = new FakeGamma();
        foreach (var (path, fixture) in routes)
        {
            gamma.Routes[path] = (HttpStatusCode.OK, Fixture(fixture));
        }

        return gamma;
    }

    [Fact]
    public async Task FR408_maps_the_market_fields_from_the_fixture()
    {
        var gamma = Gamma(("/markets/slug/" + Slug, "polymarket-market-open"));

        var market = await Source(gamma).GetMarketAsync(Slug, Ct);

        Assert.Equal(Slug, market.Slug);
        Assert.Equal("Will it rain in London on Friday?", market.Question);
        Assert.StartsWith("This market resolves Yes if the Met Office records rain", market.Rules, StringComparison.Ordinal);
        Assert.Equal(new DateTimeOffset(2031, 6, 30, 12, 0, 0, TimeSpan.Zero), market.EndDate);
        Assert.Equal(["Yes", "No"], market.Outcomes);
        Assert.Equal((0.48m, 125000.5m, false, (MarketResolution?)null), (market.YesPrice, market.Volume, market.Closed, market.Resolution));
        Assert.Equal((null, (int?)null), (market.EventSlug, market.EventMarkets));
    }

    [Fact]
    public async Task FR408_the_slug_an_event_url_and_a_market_url_map_to_the_same_market()
    {
        var gamma = Gamma(("/markets/slug/" + Slug, "polymarket-market-open"), ("/events/slug/london-rain-friday", "polymarket-event-one-market"));
        var source = Source(gamma);

        var bySlug = await source.GetMarketAsync(Slug, Ct);
        var byMarketUrl = await source.GetMarketAsync("https://polymarket.com/market/" + Slug, Ct);
        var byEventUrl = await source.GetMarketAsync("polymarket.com/event/london-rain-friday", Ct);
        var byEventMarketUrl = await source.GetMarketAsync($"https://www.polymarket.com/event/london-rain-friday/{Slug}?tid=1", Ct);

        Assert.All(new[] { byMarketUrl, byEventUrl, byEventMarketUrl }, m =>
            Assert.Equal((bySlug.Slug, bySlug.Question, bySlug.YesPrice, bySlug.EndDate), (m.Slug, m.Question, m.YesPrice, m.EndDate)));
        Assert.Equal(("london-rain-friday", (int?)1), (byEventUrl.EventSlug, byEventUrl.EventMarkets));
        Assert.Equal(
            ["/markets/slug/" + Slug, "/markets/slug/" + Slug, "/events/slug/london-rain-friday", "/markets/slug/" + Slug],
            gamma.Requests.Select(r => r.RequestUri!.AbsolutePath));
        Assert.All(gamma.Requests, r => Assert.Equal((HttpMethod.Get, "gamma.test"), (r.Method, r.RequestUri!.Host)));
    }

    [Fact]
    public async Task FR408_an_event_with_several_markets_is_returned_as_the_event_for_the_O2_veto()
    {
        var gamma = Gamma(("/events/slug/london-weather", "polymarket-event-four-markets"));

        var byUrl = await Source(gamma).GetMarketAsync("https://polymarket.com/event/london-weather", Ct);
        var bySlug = await Source(gamma).GetMarketAsync("london-weather", Ct);

        Assert.All(new[] { byUrl, bySlug }, e =>
        {
            Assert.Equal(("london-weather", "london-weather", (int?)4), (e.Slug, e.EventSlug, e.EventMarkets));
            Assert.Empty(e.Outcomes);
            Assert.Null(e.YesPrice);
        });
        var findings = MarketOpen(MarketSnapshotRules.MarketJson(byUrl), DateTimeOffset.UnixEpoch);
        Assert.Equal(["O2: event london-weather has 4 markets; give a market slug"], findings);
    }

    /// <summary>FR-518 (1.0.0): the O1–O3 veto is the forecasting pack's <c>market-open</c> rule (was
    /// <c>MarketSnapshotRules.Open</c>), evaluated as the engine evaluates it over a stored market and the run's start.</summary>
    private static IReadOnlyList<string> MarketOpen(string market, DateTimeOffset started)
    {
        var registration = new PackRegistration(ForecastingPack.PackId);
        new ForecastingPack().Register(registration);
        var rule = Assert.IsType<CheckRule>(PackRuleSet.Load(registration.Rules).Find(ForecastingRules.MarketOpen));
        var inputs = JsonSerializer.SerializeToElement(new JsonObject
        {
            ["market"] = JsonNode.Parse(market),
            ["run"] = new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["startedAt"] = DeclaredInputValues.Time(started) },
        });
        return CheckRuleEvaluator.Evaluate(rule, inputs, Ct).Findings;
    }

    [Theory]
    [InlineData("polymarket-market-resolved-yes", MarketResolution.Yes)]
    [InlineData("polymarket-market-resolved-no", MarketResolution.No)]
    [InlineData("polymarket-market-resolved-void", MarketResolution.Void)]
    [InlineData("polymarket-market-closed-pending", null)]
    [InlineData("polymarket-market-open", null)]
    public async Task FR408_FR415_the_resolution_comes_from_the_settled_prices_of_a_closed_market(string fixture, MarketResolution? expected)
    {
        var market = await Source(Gamma(("/markets/slug/" + Slug, fixture))).GetMarketAsync(Slug, Ct);

        Assert.Equal(expected, market.Resolution);
    }

    [Fact]
    public async Task FR408_a_multi_outcome_market_has_no_yes_price_and_its_outcomes_as_given()
    {
        var market = await Source(Gamma(("/markets/slug/which-london-borough-is-wettest", "polymarket-market-multi-outcome")))
            .GetMarketAsync("which-london-borough-is-wettest", Ct);

        Assert.Equal(["Camden", "Hackney", "Lambeth"], market.Outcomes);
        Assert.Null(market.YesPrice);
    }

    private static async Task<PredictionMarketException> FailsAsync(PolymarketMarketSource source, string market) =>
        await Assert.ThrowsAsync<PredictionMarketException>(() => source.GetMarketAsync(market, Ct));

    [Fact]
    public async Task FR408_a_404_gives_market_data_not_found()
    {
        var gamma = new FakeGamma();

        var bare = await FailsAsync(Source(gamma), "no-such-market");
        var url = await FailsAsync(Source(gamma), "https://polymarket.com/market/no-such-market");

        Assert.Equal((MarketDataErrorCodes.NotFound, MarketDataErrorCodes.NotFound), (bare.ErrorCode, url.ErrorCode));
        Assert.Equal(["/markets/slug/no-such-market", "/events/slug/no-such-market", "/markets/slug/no-such-market"], gamma.Requests.Select(r => r.RequestUri!.AbsolutePath));
    }

    [Theory]
    [InlineData("https://example.com/market/" + Slug)]
    [InlineData("https://polymarket.com/profile/someone")]
    [InlineData("Will it rain?")]
    [InlineData("")]
    public async Task FR408_anything_but_a_slug_or_a_polymarket_url_is_not_found_without_a_request(string market)
    {
        var gamma = new FakeGamma();

        Assert.Equal(MarketDataErrorCodes.NotFound, (await FailsAsync(Source(gamma), market)).ErrorCode);
        Assert.Empty(gamma.Requests);
    }

    [Fact]
    public async Task FR408_three_503s_give_market_data_unavailable_after_two_retries()
    {
        var gamma = new FakeGamma();
        foreach (var _ in Enumerable.Range(0, 3))
        {
            gamma.Sequence.Enqueue(HttpStatusCode.ServiceUnavailable);
        }

        var failed = await FailsAsync(Source(gamma), Slug);

        Assert.Equal(MarketDataErrorCodes.Unavailable, failed.ErrorCode);
        Assert.Equal("Polymarket answered 503 for /markets/slug/" + Slug + " after 3 attempts.", failed.Message);
        Assert.Equal(3, gamma.Requests.Count);
    }

    [Fact]
    public async Task FR408_two_503s_then_an_answer_succeeds_on_the_third_attempt()
    {
        var gamma = Gamma(("/markets/slug/" + Slug, "polymarket-market-open"));
        gamma.Sequence.Enqueue(HttpStatusCode.BadGateway);
        gamma.Sequence.Enqueue(HttpStatusCode.ServiceUnavailable);

        Assert.Equal(Slug, (await Source(gamma).GetMarketAsync(Slug, Ct)).Slug);
        Assert.Equal(3, gamma.Requests.Count);
    }

    [Fact]
    public async Task FR408_timeouts_are_retried_twice_then_unavailable()
    {
        var gamma = new FakeGamma { Hang = true };

        var failed = await FailsAsync(Source(gamma), Slug);

        Assert.Equal(MarketDataErrorCodes.Unavailable, failed.ErrorCode);
        Assert.Contains("didn't answer", failed.Message, StringComparison.Ordinal);
        Assert.Equal(3, gamma.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task FR408_other_failures_are_unavailable_without_a_retry(HttpStatusCode status)
    {
        var gamma = new FakeGamma();
        gamma.Sequence.Enqueue(status);

        Assert.Equal(MarketDataErrorCodes.Unavailable, (await FailsAsync(Source(gamma), Slug)).ErrorCode);
        Assert.Single(gamma.Requests);
    }

    [Fact]
    public async Task FR408_a_response_over_the_cap_or_not_json_is_unavailable()
    {
        var big = Gamma();
        big.Routes["/markets/slug/" + Slug] = (HttpStatusCode.OK, "[" + new string(' ', 4096) + "]");
        var broken = Gamma();
        broken.Routes["/markets/slug/" + Slug] = (HttpStatusCode.OK, "<html>maintenance</html>");

        var tooLarge = await FailsAsync(Source(big, limits: Fast with { MaxResponseBytes = 1024 }), Slug);
        var notJson = await FailsAsync(Source(broken), Slug);

        Assert.Equal((MarketDataErrorCodes.Unavailable, MarketDataErrorCodes.Unavailable), (tooLarge.ErrorCode, notJson.ErrorCode));
        Assert.Contains("over 1 KB", tooLarge.Message, StringComparison.Ordinal);
        Assert.Equal(2 * 1024 * 1024, PolymarketLimits.Default.MaxResponseBytes);
        Assert.Equal((TimeSpan.FromSeconds(10), 2), (PolymarketLimits.Default.AttemptTimeout, PolymarketLimits.Default.Retries));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://gamma.test")]
    public async Task FR408_an_invalid_base_url_is_unavailable_without_a_request(string baseUrl)
    {
        var gamma = new FakeGamma();

        var failed = await FailsAsync(Source(gamma, baseUrl), Slug);

        Assert.Equal(MarketDataErrorCodes.Unavailable, failed.ErrorCode);
        Assert.Empty(gamma.Requests);
    }

    [Fact]
    public void FR408_the_base_url_defaults_to_the_public_gamma_api()
    {
        Assert.Equal("https://gamma-api.polymarket.com", new PolymarketOptions().BaseUrl);
        Assert.Equal("MarketData:Polymarket", PolymarketOptions.SectionName);
    }

    /// <summary>FR-408, SPEC §8: the adapter only reads. Its sources send no request but GET, and hold no order, wallet,
    /// position or credential code.</summary>
    [Fact]
    public void FR408_the_adapter_sends_only_gets_and_has_no_order_wallet_or_auth_code()
    {
        var folder = Path.Combine(SourceRoot(), "Tevrin.Infrastructure", "MarketData", "Polymarket");
        var sources = Directory.EnumerateFiles(folder, "*.cs").Select(File.ReadAllText).ToList();
        string[] forbidden =
        [
            "HttpMethod.Post", "HttpMethod.Put", "HttpMethod.Delete", "HttpMethod.Patch", "PostAsync", "PutAsync", "DeleteAsync", "PatchAsync",
            "Authorization", "ApiKey", "Wallet", "wallet", "PrivateKey", "/order", "clob",
        ];

        Assert.NotEmpty(sources);
        Assert.Contains(sources, s => s.Contains("HttpMethod.Get", StringComparison.Ordinal));
        var found = forbidden.Where(word => sources.Any(s => s.Contains(word, StringComparison.Ordinal))).ToList();
        Assert.True(found.Count == 0, "Found: " + string.Join(", ", found));
    }

    /// <summary><c>backend/src</c>, found by walking up from the test binaries.</summary>
    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Tevrin.Infrastructure", "Tevrin.Infrastructure.csproj");
            if (File.Exists(candidate))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new InvalidOperationException($"backend/src not found above {AppContext.BaseDirectory}.");
    }
}
