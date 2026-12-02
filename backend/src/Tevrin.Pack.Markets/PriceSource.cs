using Tevrin.Engine.Domain.Common;

namespace Tevrin.Pack.Markets;

/// <summary>
/// FR-418, D-0.9.0-22: the price history the desk reads, declared by the pack and implemented by the host (FR-419: the
/// read-only Alpaca market data adapter in <c>Tevrin.Infrastructure/MarketData/Alpaca</c>). The pack makes no network calls
/// itself (SPEC §8). Nothing here places, changes or reads orders or positions (FR-425).
/// </summary>
public interface IPriceHistorySource
{
    /// <summary>The daily bars of <paramref name="symbol"/> from <paramref name="since"/> to <paramref name="until"/>
    /// (inclusive), oldest first.</summary>
    /// <exception cref="PriceHistoryException">The symbol isn't found (<see cref="MarketDataErrorCodes.NotFound"/>), or the
    /// source isn't configured, timed out or failed after its retries (<see cref="MarketDataErrorCodes.Unavailable"/>).</exception>
    Task<IReadOnlyList<DailyBar>> GetDailyBarsAsync(string symbol, DateTimeOffset since, DateTimeOffset until, CancellationToken cancellationToken);

    /// <summary>The asset <paramref name="symbol"/> names: its name, exchange, class and whether it's tradable.</summary>
    /// <exception cref="PriceHistoryException">As <see cref="GetDailyBarsAsync"/>.</exception>
    Task<MarketAsset> GetAssetAsync(string symbol, CancellationToken cancellationToken);
}

/// <summary>One daily bar: the session's date (exchange time) and its prices and volume.</summary>
public sealed record DailyBar(DateOnly Date, decimal Open, decimal High, decimal Low, decimal Close, decimal Volume);

/// <summary>FR-418: an asset as the source describes it. <see cref="Class"/> is the source's asset class (<c>us_equity</c>
/// for US stocks and ETFs, §4.97 U1).</summary>
public sealed record MarketAsset(string Symbol, string Name, string Exchange, string Class, bool Tradable)
{
    /// <summary>§4.97 U1: the only asset class the desk researches.</summary>
    public const string UsEquity = "us_equity";
}

/// <summary>§6: a price data failure, carrying its stage error code (<see cref="MarketDataErrorCodes"/>). The handlers turn
/// it into a failed stage with that code; it never escapes as an unhandled error.</summary>
public sealed class PriceHistoryException : Exception
{
    public PriceHistoryException()
        : this(MarketDataErrorCodes.Unavailable, "Market data couldn't be loaded.")
    {
    }

    public PriceHistoryException(string message)
        : this(MarketDataErrorCodes.Unavailable, message)
    {
    }

    public PriceHistoryException(string message, Exception innerException)
        : base(message, innerException) => ErrorCode = MarketDataErrorCodes.Unavailable;

    public PriceHistoryException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException) => ErrorCode = errorCode;

    /// <summary><see cref="MarketDataErrorCodes.Unavailable"/> or <see cref="MarketDataErrorCodes.NotFound"/>.</summary>
    public string ErrorCode { get; }
}

/// <summary>
/// FR-418: what the markets guards and handlers read besides the engine's facts. A veto guard and a handler get no
/// artifacts, so the host (<c>MarketsPipelineRegistration</c>) supplies the run's artifacts (a project-scope key at the
/// version the run pinned) and start time from its stores, as the forecasting and studio inputs sources do.
/// </summary>
public interface IMarketsInputsSource
{
    /// <summary>The run's pinned version of a project-scope key (<c>desk_profile</c>, <c>portfolio</c>), else its newest
    /// current plain version of <paramref name="artifactKey"/> (not a variant or follow-up output; not superseded,
    /// invalidated, rejected or corrupted), or <c>null</c> when it has none.</summary>
    Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken);

    /// <summary>§4.97: when the run started, or <c>null</c> when it isn't found.</summary>
    Task<DateTimeOffset?> ReadRunStartAsync(Guid runId, CancellationToken cancellationToken);
}
