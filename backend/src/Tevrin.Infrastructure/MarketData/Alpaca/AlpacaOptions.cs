using Microsoft.Extensions.Options;

namespace Tevrin.Infrastructure.MarketData.Alpaca;

/// <summary>
/// FR-419, FR-429: the Alpaca market data adapter's configuration (<c>MarketData:Alpaca</c>). The key id and secret are
/// secrets (user-secrets, <c>secrets.env</c>, Railway variables), optional: without them the host starts, and market
/// research runs fail at <c>snapshot</c> with <c>MARKET_DATA_UNAVAILABLE</c>. The base URLs and the feed are checked at
/// start-up (<see cref="AlpacaOptionsValidator"/>). Only market data and the paper API's asset lookup are called.
/// </summary>
public sealed class AlpacaOptions
{
    public const string SectionName = "MarketData:Alpaca";

    /// <summary>Alpaca's market data API (bars).</summary>
    public const string DefaultDataBaseUrl = "https://data.alpaca.markets";

    /// <summary>Alpaca's paper API, used for the asset lookup only (FR-419).</summary>
    public const string DefaultAssetBaseUrl = "https://paper-api.alpaca.markets";

    /// <summary>The live trading API's host, which the asset lookup must never use (FR-419: the paper host only).</summary>
    public const string LiveTradingHost = "api.alpaca.markets";

    /// <summary>The free feed (SPEC Q5).</summary>
    public const string DefaultFeed = "iex";

    public static IReadOnlyList<string> Feeds { get; } = ["iex", "sip"];

    /// <summary><c>MarketData:Alpaca:KeyId</c>: the data key id (secret). Sent as a request header; never logged.</summary>
    public string? KeyId { get; set; }

    /// <summary><c>MarketData:Alpaca:SecretKey</c>: the data key secret (secret). Sent as a request header; never logged.</summary>
    public string? SecretKey { get; set; }

    /// <summary><c>MarketData:Alpaca:Feed</c>: <c>iex</c> (default; also when blank) or <c>sip</c>.</summary>
    public string Feed { get; set; } = DefaultFeed;

    /// <summary><c>MarketData:Alpaca:DataBaseUrl</c>: an absolute <c>http</c> or <c>https</c> URL.</summary>
    public string DataBaseUrl { get; set; } = DefaultDataBaseUrl;

    /// <summary><c>MarketData:Alpaca:AssetBaseUrl</c>: an absolute <c>http</c> or <c>https</c> URL, never the live trading
    /// host.</summary>
    public string AssetBaseUrl { get; set; } = DefaultAssetBaseUrl;

    /// <summary>The feed requested: <see cref="Feed"/> trimmed and lower-cased, or <see cref="DefaultFeed"/> when blank (an
    /// empty variable means the default, not a bad value).</summary>
    public string EffectiveFeed => string.IsNullOrWhiteSpace(Feed) ? DefaultFeed : Feed.Trim().ToLowerInvariant();

    /// <summary>Both keys are set.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(KeyId) && !string.IsNullOrWhiteSpace(SecretKey);

    /// <summary>An absolute http(s) base URL with a trailing slash, or <c>null</c>.</summary>
    public static Uri? BaseUri(string? configured)
    {
        var value = configured?.Trim();
        if (string.IsNullOrEmpty(value) || !Uri.TryCreate(value.EndsWith('/') ? value : value + "/", UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        return uri;
    }
}

/// <summary>FR-429: <see cref="AlpacaOptions"/> at start-up. The keys are optional; the feed must be <c>iex</c> or
/// <c>sip</c>, both base URLs absolute http(s), and the asset base URL not the live trading API.</summary>
public sealed class AlpacaOptionsValidator : IValidateOptions<AlpacaOptions>
{
    public ValidateOptionsResult Validate(string? name, AlpacaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();
        if (!AlpacaOptions.Feeds.Contains(options.EffectiveFeed, StringComparer.Ordinal))
        {
            failures.Add($"{AlpacaOptions.SectionName}:Feed must be iex or sip.");
        }

        if (AlpacaOptions.BaseUri(options.DataBaseUrl) is null)
        {
            failures.Add($"{AlpacaOptions.SectionName}:DataBaseUrl must be an absolute http(s) URL.");
        }

        if (AlpacaOptions.BaseUri(options.AssetBaseUrl) is not { } assets)
        {
            failures.Add($"{AlpacaOptions.SectionName}:AssetBaseUrl must be an absolute http(s) URL.");
        }
        else if (string.Equals(assets.Host, AlpacaOptions.LiveTradingHost, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"{AlpacaOptions.SectionName}:AssetBaseUrl must be the paper API ({AlpacaOptions.DefaultAssetBaseUrl}), not the live trading API.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>
/// SPEC §8, FR-419: the adapter's request limits, as FR-408's: a 10 s timeout per attempt, 2 retries on a 5xx answer or a
/// timeout, and a 2 MB response cap. Fixed in code; tests pass shorter ones.
/// </summary>
public sealed record AlpacaLimits(TimeSpan AttemptTimeout, int Retries, long MaxResponseBytes, TimeSpan RetryDelay)
{
    public static AlpacaLimits Default { get; } = new(TimeSpan.FromSeconds(10), 2, 2 * 1024 * 1024, TimeSpan.FromMilliseconds(500));
}
