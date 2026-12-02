namespace Tevrin.Engine.Domain.Common;

/// <summary>
/// SPEC §6 (0.9.0): the stage error codes of market data failures, shared by every pack that reads market data through
/// a host adapter (the forecasting desk's Polymarket source, the markets desk's Alpaca source). They're a failed stage
/// execution's or job's <c>errorCode</c>, not HTTP responses. Kept in the engine domain so packs and adapters reuse them
/// without referencing each other.
/// </summary>
public static class MarketDataErrorCodes
{
    /// <summary>The adapter isn't configured, timed out, or failed after its retries.</summary>
    public const string Unavailable = "MARKET_DATA_UNAVAILABLE";

    /// <summary>The market or symbol doesn't exist at the source.</summary>
    public const string NotFound = "MARKET_DATA_NOT_FOUND";
}
