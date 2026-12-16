using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Runtime.MarketData;

/// <summary>
/// FR-418, D-0.9.0-22: the price history the market research desk reads, implemented by the host (FR-419: the read-only
/// Alpaca market data adapter in <c>Tevrin.Infrastructure/MarketData/Alpaca</c>). FR-581 (1.1.0): declared by the engine,
/// so the adapter's project references no packs project. The pack makes no network calls itself (SPEC §8). Nothing here
/// places, changes or reads orders or positions (FR-425).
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
