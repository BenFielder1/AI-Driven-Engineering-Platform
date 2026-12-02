using System.Net;
using Microsoft.Extensions.Logging;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Infrastructure.MarketData.Alpaca;

namespace Tevrin.UnitTests.MarketData;

/// <summary>FR-419, FR-429, SPEC §8: retries, timeouts, the size cap, refused keys, start-up validation, redaction, and that
/// the adapter only reads market data.</summary>
public partial class AlpacaPriceHistorySourceTests
{
    [Fact]
    public async Task FR419_three_503s_give_market_data_unavailable_after_two_retries_and_two_then_an_answer_succeed()
    {
        var failing = new FakeAlpaca();
        foreach (var _ in Enumerable.Range(0, 3))
        {
            failing.Sequence.Enqueue(HttpStatusCode.ServiceUnavailable);
        }

        var recovering = Alpaca();
        recovering.Sequence.Enqueue(HttpStatusCode.BadGateway);
        recovering.Sequence.Enqueue(HttpStatusCode.ServiceUnavailable);

        var failed = await FailsAsync(() => Source(failing).GetAssetAsync("NVDA", Ct));
        var asset = await Source(recovering).GetAssetAsync("NVDA", Ct);

        Assert.Equal((MarketDataErrorCodes.Unavailable, "Alpaca answered 503 for /v2/assets/NVDA after 3 attempts."), (failed.ErrorCode, failed.Message));
        Assert.Equal(3, failing.Requests.Count);
        Assert.Equal(("NVDA", 3), (asset.Symbol, recovering.Requests.Count));
    }

    [Fact]
    public async Task FR419_timeouts_are_retried_twice_then_unavailable()
    {
        var alpaca = new FakeAlpaca { Hang = true };

        var failed = await FailsAsync(() => Source(alpaca).GetDailyBarsAsync("NVDA", Since, Until, Ct));

        Assert.Equal(MarketDataErrorCodes.Unavailable, failed.ErrorCode);
        Assert.Contains("didn't answer", failed.Message, StringComparison.Ordinal);
        Assert.Equal(3, alpaca.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Alpaca refused the market data keys (401).")]
    [InlineData(HttpStatusCode.Forbidden, "Alpaca refused the market data keys (403).")]
    [InlineData(HttpStatusCode.MovedPermanently, "Alpaca answered 301 for /v2/assets/NVDA.")]
    [InlineData(HttpStatusCode.TooManyRequests, "Alpaca answered 429 for /v2/assets/NVDA.")]
    public async Task FR419_refused_keys_redirects_and_other_failures_are_unavailable_without_a_retry(HttpStatusCode status, string message)
    {
        var alpaca = new FakeAlpaca();
        alpaca.Sequence.Enqueue(status);

        var failed = await FailsAsync(() => Source(alpaca).GetAssetAsync("NVDA", Ct));

        Assert.Equal((MarketDataErrorCodes.Unavailable, message), (failed.ErrorCode, failed.Message));
        Assert.Single(alpaca.Requests);
    }

    [Fact]
    public async Task FR419_a_response_over_the_cap_or_not_json_is_unavailable()
    {
        var big = new FakeAlpaca();
        big.Routes["/v2/assets/NVDA"] = (HttpStatusCode.OK, "{" + new string(' ', 4096) + "}");
        var broken = new FakeAlpaca();
        broken.Routes["/v2/assets/NVDA"] = (HttpStatusCode.OK, "<html>maintenance</html>");

        var tooLarge = await FailsAsync(() => Source(big, limits: Fast with { MaxResponseBytes = 1024 }).GetAssetAsync("NVDA", Ct));
        var notJson = await FailsAsync(() => Source(broken).GetAssetAsync("NVDA", Ct));

        Assert.Equal((MarketDataErrorCodes.Unavailable, MarketDataErrorCodes.Unavailable), (tooLarge.ErrorCode, notJson.ErrorCode));
        Assert.Contains("over 1 KB", tooLarge.Message, StringComparison.Ordinal);
        Assert.Equal((TimeSpan.FromSeconds(10), 2, 2L * 1024 * 1024), (AlpacaLimits.Default.AttemptTimeout, AlpacaLimits.Default.Retries, AlpacaLimits.Default.MaxResponseBytes));
    }

    [Fact]
    public void FR429_options_default_to_the_data_and_paper_hosts_and_iex_and_keys_are_optional()
    {
        var defaults = new AlpacaOptions();

        Assert.Equal(("MarketData:Alpaca", "https://data.alpaca.markets", "https://paper-api.alpaca.markets", "iex", false),
            (AlpacaOptions.SectionName, defaults.DataBaseUrl, defaults.AssetBaseUrl, defaults.Feed, defaults.IsConfigured));
        Assert.True(new AlpacaOptionsValidator().Validate(null, defaults).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("SIP")]
    public async Task FR429_a_blank_feed_means_iex_and_doesnt_stop_start_up(string feed)
    {
        var options = Configured();
        options.Feed = feed;
        var alpaca = Alpaca();

        Assert.True(new AlpacaOptionsValidator().Validate(null, options).Succeeded);
        await Source(alpaca, options).GetDailyBarsAsync("NVDA", Since, Until, Ct);
        Assert.Contains(feed == "SIP" ? "feed=sip" : "feed=iex", alpaca.Requests[0].RequestUri!.Query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("iex", "https://data.alpaca.markets", "https://api.alpaca.markets", "AssetBaseUrl must be the paper API")]
    [InlineData("iex", "not a url", "https://paper-api.alpaca.markets", "DataBaseUrl must be an absolute http(s) URL")]
    [InlineData("delayed", "https://data.alpaca.markets", "https://paper-api.alpaca.markets", "Feed must be iex or sip")]
    public void FR419_FR429_start_up_validation_refuses_the_live_trading_host_a_bad_url_and_a_bad_feed(string feed, string data, string assets, string failure)
    {
        var result = new AlpacaOptionsValidator().Validate(null, new AlpacaOptions { Feed = feed, DataBaseUrl = data, AssetBaseUrl = assets });

        Assert.True(result.Failed);
        Assert.Contains(failure, result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void FR429_secret_redaction_masks_the_alpaca_key_headers()
    {
        var redacted = SecretRedaction.Redact("APCA-API-KEY-ID: AKID1234567 apca-api-secret-key=s3cretvalue99");

        Assert.Equal("APCA-API-KEY-ID: [redacted] apca-api-secret-key=[redacted]", redacted);
    }

    /// <summary>FR-429: with keys configured, neither value reaches the adapter's log, even on failures.</summary>
    [Fact]
    public async Task FR429_the_adapters_log_never_holds_the_key_values()
    {
        var logger = new CapturingLogger();
        var alpaca = Alpaca();
        alpaca.Sequence.Enqueue(HttpStatusCode.Unauthorized);

        await FailsAsync(() => Source(alpaca, logger: logger).GetAssetAsync("NVDA", Ct));
        await Source(alpaca, logger: logger).GetDailyBarsAsync("NVDA", Since, Until, Ct);

        Assert.NotEmpty(logger.Lines);
        Assert.All(logger.Lines, line =>
        {
            Assert.DoesNotContain(KeyId, line, StringComparison.Ordinal);
            Assert.DoesNotContain(Secret, line, StringComparison.Ordinal);
        });
    }

    /// <summary>FR-419, FR-425, SPEC §8: the adapter only reads market data. Its sources send no request but GET, and call
    /// no order, position or account endpoint of the trading API.</summary>
    [Fact]
    public void FR419_FR425_the_adapter_sends_only_gets_and_has_no_order_position_or_account_code()
    {
        var folder = Path.Combine(SourceRoot(), "Tevrin.Infrastructure", "MarketData", "Alpaca");
        var sources = Directory.EnumerateFiles(folder, "*.cs").Select(File.ReadAllText).ToList();
        string[] forbidden =
        [
            "HttpMethod.Post", "HttpMethod.Put", "HttpMethod.Delete", "HttpMethod.Patch", "PostAsync", "PutAsync", "DeleteAsync", "PatchAsync",
            "/orders", "/positions", "/account", "/watchlists", "client_order_id", "qty", "notional",
        ];

        Assert.NotEmpty(sources);
        Assert.Contains(sources, s => s.Contains("HttpMethod.Get", StringComparison.Ordinal));
        var found = forbidden.Where(word => sources.Any(s => s.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();
        Assert.True(found.Count == 0, "Found: " + string.Join(", ", found));
        var paths = sources.SelectMany(s => System.Text.RegularExpressions.Regex.Matches(s, "\"v2/[a-z]+").Select(m => m.Value)).Distinct().Order();
        Assert.Equal(["\"v2/assets", "\"v2/stocks"], paths);
    }

    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Tevrin.Infrastructure", "Tevrin.Infrastructure.csproj")))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new InvalidOperationException($"backend/src not found above {AppContext.BaseDirectory}.");
    }

    private sealed class CapturingLogger : ILogger<AlpacaPriceHistorySource>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            Lines.Add(formatter(state, exception) + " " + state);
        }
    }
}
