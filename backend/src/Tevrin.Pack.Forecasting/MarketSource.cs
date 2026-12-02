using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Forecasting;

/// <summary>
/// FR-407, D-0.9.0-22: the market data the desk reads, declared by the pack and implemented by the host (FR-408: the
/// read-only Polymarket adapter in <c>Tevrin.Infrastructure/MarketData/Polymarket</c>). The pack makes no network calls
/// itself (SPEC §8). Another venue would be another implementation, with no pack change (Q7).
/// </summary>
public interface IPredictionMarketSource
{
    /// <summary>
    /// The market <paramref name="market"/> names (§4.93: a market slug, <c>polymarket.com/market/&lt;m&gt;</c>,
    /// <c>polymarket.com/event/&lt;e&gt;/&lt;m&gt;</c> or <c>polymarket.com/event/&lt;e&gt;</c>), read now. An event with
    /// exactly one market resolves to that market; an event with several is returned as that event, with
    /// <see cref="PredictionMarket.EventMarkets"/> &gt; 1 and no outcomes, so the snapshot can veto it (<c>O2</c>).
    /// </summary>
    /// <exception cref="PredictionMarketException">The market isn't found (<see cref="MarketDataErrorCodes.NotFound"/>),
    /// or the source isn't configured, timed out or failed after its retries (<see cref="MarketDataErrorCodes.Unavailable"/>).</exception>
    Task<PredictionMarket> GetMarketAsync(string market, CancellationToken cancellationToken);
}

/// <summary>§4.93: how a market settled. <c>null</c> on <see cref="PredictionMarket.Resolution"/> means not yet.</summary>
public enum MarketResolution
{
    Yes = 0,

    No = 1,

    /// <summary>Refunded, or settled at 50/50.</summary>
    Void = 2,
}

/// <summary>
/// FR-407: one market as the source read it: its slug, question, rules (the source's description text, untrusted),
/// end date, outcome names, the Yes outcome's price (0–1; <c>null</c> without a Yes outcome), volume, whether it's
/// closed, and how it resolved.
/// </summary>
public sealed record PredictionMarket(
    string Slug,
    string Question,
    string Rules,
    DateTimeOffset? EndDate,
    IReadOnlyList<string> Outcomes,
    decimal? YesPrice,
    decimal? Volume,
    bool Closed,
    MarketResolution? Resolution)
{
    /// <summary>The event the market was found through (<c>polymarket.com/event/&lt;e&gt;</c>), or <c>null</c>.</summary>
    public string? EventSlug { get; init; }

    /// <summary>How many markets that event has (<c>null</c> when not read through an event). Above 1, this record is the
    /// event itself, not a market (§4.93 O2).</summary>
    public int? EventMarkets { get; init; }
}

/// <summary>§6: a market data failure, carrying its stage error code (<see cref="MarketDataErrorCodes"/>). The handlers
/// turn it into a failed stage with that code; it never escapes as an unhandled error.</summary>
public sealed class PredictionMarketException : Exception
{
    public PredictionMarketException()
        : this(MarketDataErrorCodes.Unavailable, "Market data couldn't be loaded.")
    {
    }

    public PredictionMarketException(string message)
        : this(MarketDataErrorCodes.Unavailable, message)
    {
    }

    public PredictionMarketException(string message, Exception innerException)
        : base(message, innerException) => ErrorCode = MarketDataErrorCodes.Unavailable;

    public PredictionMarketException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException) => ErrorCode = errorCode;

    /// <summary><see cref="MarketDataErrorCodes.Unavailable"/> or <see cref="MarketDataErrorCodes.NotFound"/>.</summary>
    public string ErrorCode { get; }
}

/// <summary>
/// FR-407: what the forecasting guards and handlers read besides the engine's facts. A veto guard and a handler get no
/// artifacts, so the host (<c>ForecastingPipelineRegistration</c>) supplies the run's artifacts and start time from its
/// stores, as the studio and careers inputs sources do.
/// </summary>
public interface IForecastingInputsSource
{
    /// <summary>The run's newest current plain version of <paramref name="artifactKey"/> (not a variant or follow-up output;
    /// not superseded, invalidated, rejected or corrupted), or <c>null</c> when it has none.</summary>
    Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken);

    /// <summary>§4.93 O3: when the run started, or <c>null</c> when it isn't found.</summary>
    Task<DateTimeOffset?> ReadRunStartAsync(GuardContext context, CancellationToken cancellationToken);
}
