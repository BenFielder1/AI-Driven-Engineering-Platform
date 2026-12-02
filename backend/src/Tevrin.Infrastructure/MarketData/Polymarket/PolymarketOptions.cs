namespace Tevrin.Infrastructure.MarketData.Polymarket;

/// <summary>
/// FR-408: the Polymarket adapter's configuration (<c>MarketData:Polymarket</c>). Polymarket's public market data API
/// needs no account or key, so the base URL is the only setting, and it has a default (SPEC §9).
/// </summary>
public sealed class PolymarketOptions
{
    public const string SectionName = "MarketData:Polymarket";

    /// <summary>Polymarket's public, read-only market data API (Gamma).</summary>
    public const string DefaultBaseUrl = "https://gamma-api.polymarket.com";

    /// <summary><c>MarketData:Polymarket:BaseUrl</c>: an absolute <c>http</c> or <c>https</c> URL. An invalid value
    /// doesn't stop the host; forecast runs fail at <c>snapshot</c> with <c>MARKET_DATA_UNAVAILABLE</c>.</summary>
    public string BaseUrl { get; set; } = DefaultBaseUrl;
}

/// <summary>
/// SPEC §8, FR-408: the adapter's request limits: a 10 s timeout per attempt, 2 retries on a 5xx answer or a timeout,
/// and a 2 MB response cap. Fixed in code (not configuration); tests pass shorter ones.
/// </summary>
public sealed record PolymarketLimits(TimeSpan AttemptTimeout, int Retries, long MaxResponseBytes, TimeSpan RetryDelay)
{
    public static PolymarketLimits Default { get; } = new(TimeSpan.FromSeconds(10), 2, 2 * 1024 * 1024, TimeSpan.FromMilliseconds(500));
}
