using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.MarketData;
using Tevrin.Infrastructure.MarketData.Alpaca;

namespace Tevrin.UnitTests.MarketData;

/// <summary>
/// FR-419, FR-429: the Alpaca adapter on recorded-shape bars and asset JSON fixtures (<c>MarketData/Fixtures</c>), through
/// a fake <see cref="HttpMessageHandler"/>. No test calls the real API.
/// </summary>
public partial class AlpacaPriceHistorySourceTests
{
    private const string KeyId = "PKTESTKEYID0123456789";

    private const string Secret = "secretTESTvalue0123456789abcdefghij";

    private static readonly DateTimeOffset Since = new(2029, 11, 17, 22, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset Until = new(2030, 12, 2, 22, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "MarketData", "Fixtures", name + ".json"));

    /// <summary>Answers each path from <see cref="Routes"/> (404 otherwise), or with the next of <see cref="Sequence"/>.</summary>
    private sealed class FakeAlpaca : HttpMessageHandler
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
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{ "code": 40410000, "message": "not found" }""") };
        }
    }

    private static readonly AlpacaLimits Fast = AlpacaLimits.Default with { AttemptTimeout = TimeSpan.FromMilliseconds(200), RetryDelay = TimeSpan.Zero };

    private static AlpacaOptions Configured() => new()
    {
        KeyId = KeyId,
        SecretKey = Secret,
        DataBaseUrl = "https://data.alpaca.test",
        AssetBaseUrl = "https://paper-api.alpaca.test",
    };

    private static AlpacaPriceHistorySource Source(FakeAlpaca alpaca, AlpacaOptions? options = null, AlpacaLimits? limits = null, ILogger<AlpacaPriceHistorySource>? logger = null) =>
        new(new HttpClient(alpaca), Options.Create(options ?? Configured()), limits ?? Fast, logger ?? NullLogger<AlpacaPriceHistorySource>.Instance);

    private static FakeAlpaca Alpaca()
    {
        var alpaca = new FakeAlpaca();
        alpaca.Routes["/v2/stocks/NVDA/bars"] = (HttpStatusCode.OK, Fixture("alpaca-bars-nvda"));
        alpaca.Routes["/v2/assets/NVDA"] = (HttpStatusCode.OK, Fixture("alpaca-asset-nvda"));
        alpaca.Routes["/v2/assets/OLDCO"] = (HttpStatusCode.OK, Fixture("alpaca-asset-inactive"));
        return alpaca;
    }

    private static async Task<PriceHistoryException> FailsAsync(Func<Task> call) => await Assert.ThrowsAsync<PriceHistoryException>(call);

    [Fact]
    public async Task FR419_maps_daily_bars_oldest_first_with_the_session_date()
    {
        var alpaca = Alpaca();

        var bars = await Source(alpaca).GetDailyBarsAsync("nvda", Since, Until, Ct);

        Assert.Equal(
            [new DateOnly(2030, 11, 28), new DateOnly(2030, 11, 29), new DateOnly(2030, 12, 2)],
            bars.Select(b => b.Date));
        Assert.Equal(new DailyBar(new DateOnly(2030, 12, 2), 99.5m, 100.5m, 99.1m, 100.0m, 20456123m), bars[^1]);
        var request = Assert.Single(alpaca.Requests);
        Assert.Equal(
            "https://data.alpaca.test/v2/stocks/NVDA/bars?timeframe=1Day&start=2029-11-17T22%3A00%3A00Z&end=2030-12-02T22%3A00%3A00Z&limit=10000&adjustment=split&feed=iex&sort=asc",
            request.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task FR419_no_bars_is_an_empty_list_and_the_feed_is_configurable()
    {
        var alpaca = new FakeAlpaca();
        alpaca.Routes["/v2/stocks/NVDA/bars"] = (HttpStatusCode.OK, Fixture("alpaca-bars-empty"));
        var options = Configured();
        options.Feed = "sip";

        Assert.Empty(await Source(alpaca, options).GetDailyBarsAsync("NVDA", Since, Until, Ct));
        Assert.Contains("feed=sip", alpaca.Requests[0].RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR419_maps_the_asset_from_the_paper_host_and_an_inactive_asset_isnt_tradable()
    {
        var alpaca = Alpaca();

        var asset = await Source(alpaca).GetAssetAsync("NVDA", Ct);
        var inactive = await Source(alpaca).GetAssetAsync("OLDCO", Ct);

        Assert.Equal(new MarketAsset("NVDA", "NVIDIA Corporation Common Stock", "NASDAQ", MarketAsset.UsEquity, true), asset);
        Assert.False(inactive.Tradable);
        Assert.All(alpaca.Requests, r => Assert.Equal("paper-api.alpaca.test", r.RequestUri!.Host));
    }

    [Fact]
    public async Task FR419_every_request_is_a_get_to_a_configured_host_with_the_key_headers()
    {
        var alpaca = Alpaca();
        var source = Source(alpaca);

        await source.GetAssetAsync("NVDA", Ct);
        await source.GetDailyBarsAsync("NVDA", Since, Until, Ct);

        Assert.Equal(2, alpaca.Requests.Count);
        Assert.All(alpaca.Requests, r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.True(r.RequestUri!.Host is "data.alpaca.test" or "paper-api.alpaca.test", r.RequestUri.Host);
            Assert.Equal([KeyId], r.Headers.GetValues(AlpacaPriceHistorySource.KeyIdHeader));
            Assert.Equal([Secret], r.Headers.GetValues(AlpacaPriceHistorySource.SecretKeyHeader));
        });
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(KeyId, null)]
    [InlineData(null, Secret)]
    [InlineData(" ", " ")]
    public async Task FR419_without_both_keys_it_is_unavailable_with_the_configuration_message_and_no_request(string? keyId, string? secret)
    {
        var alpaca = Alpaca();
        var options = Configured();
        options.KeyId = keyId;
        options.SecretKey = secret;

        var bars = await FailsAsync(() => Source(alpaca, options).GetDailyBarsAsync("NVDA", Since, Until, Ct));
        var asset = await FailsAsync(() => Source(alpaca, options).GetAssetAsync("NVDA", Ct));

        Assert.All(new[] { bars, asset }, e => Assert.Equal((MarketDataErrorCodes.Unavailable, AlpacaPriceHistorySource.NotConfigured), (e.ErrorCode, e.Message)));
        Assert.StartsWith("Alpaca market data isn't configured", AlpacaPriceHistorySource.NotConfigured, StringComparison.Ordinal);
        Assert.Empty(alpaca.Requests);
    }

    [Fact]
    public async Task FR419_an_unknown_asset_or_invalid_symbol_is_not_found()
    {
        var alpaca = new FakeAlpaca();
        alpaca.Routes["/v2/stocks/ZZZZ/bars"] = (HttpStatusCode.UnprocessableEntity, """{ "message": "invalid symbol: ZZZZ" }""");

        Assert.Equal(MarketDataErrorCodes.NotFound, (await FailsAsync(() => Source(alpaca).GetAssetAsync("ZZZZ", Ct))).ErrorCode);
        Assert.Equal(MarketDataErrorCodes.NotFound, (await FailsAsync(() => Source(alpaca).GetDailyBarsAsync("ZZZZ", Since, Until, Ct))).ErrorCode);
        Assert.Equal(2, alpaca.Requests.Count);
        foreach (var bad in new[] { "not a symbol", ".", "..", ".A", "ABCDEFGHIJK" })
        {
            Assert.Equal(MarketDataErrorCodes.NotFound, (await FailsAsync(() => Source(alpaca).GetAssetAsync(bad, Ct))).ErrorCode);
        }

        Assert.Equal(2, alpaca.Requests.Count);
    }
}
