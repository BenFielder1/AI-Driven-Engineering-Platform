using System.Globalization;
using static Tevrin.Pack.Forecasting.ForecastingJson;

namespace Tevrin.Pack.Forecasting;

/// <summary>FR-412: one pasted news item of a forecast request.</summary>
public sealed record NewsItem(string Id, string? Title, string Text, string? PublishedAt);

/// <summary>§5.3 <c>forecast_request</c>: the market (a slug or URL), the pasted news and notes.</summary>
public sealed record ForecastRequest(string Market, IReadOnlyList<NewsItem> News, string? Notes)
{
    public static ForecastRequest Read(string? json)
    {
        using var document = Parse(json, ForecastingArtifacts.ForecastRequest);
        var root = document.RootElement;
        return new ForecastRequest(
            (Str(root, "market") ?? string.Empty).Trim(),
            [.. Arr(root, "news").Select(n => new NewsItem(Str(n, "id") ?? string.Empty, Str(n, "title"), Str(n, "text") ?? string.Empty, Str(n, "publishedAt")))],
            Str(root, "notes"));
    }
}

/// <summary>§4.93 <c>market</c> as stored: what the veto and the resolve check read back.</summary>
public sealed record MarketSnapshot(
    string Slug, DateTimeOffset? EndDate, IReadOnlyList<string> Outcomes, bool Closed, string? EventSlug, int? EventMarkets)
{
    public static MarketSnapshot Read(string? json)
    {
        using var document = Parse(json, ForecastingArtifacts.Market);
        var root = document.RootElement;
        var end = Str(root, "endDate") is { } text
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                ? parsed
                : (DateTimeOffset?)null;
        return new MarketSnapshot(
            Str(root, "slug") ?? string.Empty,
            end,
            Strings(root, "outcomes"),
            Bool(root, "closed"),
            Str(root, "eventSlug"),
            Num(root, "eventMarkets") is { } markets ? (int)markets : null);
    }
}

/// <summary>§4.93 <c>market_price</c>: the Yes price the run read.</summary>
public sealed record MarketPrice(decimal YesPrice)
{
    public static MarketPrice Read(string? json)
    {
        using var document = Parse(json, ForecastingArtifacts.MarketPrice);
        return new MarketPrice(Num(document.RootElement, "yesPrice")
            ?? throw new FormatException($"{ForecastingArtifacts.MarketPrice} has no yesPrice."));
    }
}

/// <summary>FR-412: one news brief fact: a claim grounded in a verbatim quote of a news item.</summary>
public sealed record NewsFact(string Id, string Claim, string NewsId, string Quote);

/// <summary>§5.3 <c>news_brief</c>: what the grounding guard reads.</summary>
public sealed record NewsBrief(IReadOnlyList<NewsFact> Facts)
{
    public static NewsBrief Read(string? json)
    {
        using var document = Parse(json, ForecastingArtifacts.NewsBrief);
        return new NewsBrief([.. Arr(document.RootElement, "facts").Select(f => new NewsFact(
            Str(f, "id") ?? string.Empty, Str(f, "claim") ?? string.Empty, Str(f, "newsId") ?? string.Empty, Str(f, "quote") ?? string.Empty))]);
    }
}

/// <summary>FR-413: one forecaster's <c>forecast</c>, labelled with its branch (the agent key).</summary>
public sealed record BranchForecast(string Agent, decimal Probability, string Confidence)
{
    public static BranchForecast Read(string agent, string? json)
    {
        using var document = Parse(json, $"{ForecastingArtifacts.Forecast} ({agent})");
        var root = document.RootElement;
        return new BranchForecast(
            agent,
            Num(root, "probability") ?? throw new FormatException($"{ForecastingArtifacts.Forecast} ({agent}) has no probability."),
            Str(root, "confidence") ?? string.Empty);
    }
}

/// <summary>The pack's decimal rules: §4.94 and §4.96 round half up (away from zero) with decimal arithmetic.</summary>
public static class ForecastingNumbers
{
    /// <summary><paramref name="value"/> rounded half up to <paramref name="places"/>, keeping that many places (so
    /// <c>0.16</c> to 3 places is <c>0.160</c>, and is written so).</summary>
    public static decimal Round(decimal value, int places)
    {
        var rounded = decimal.Round(value, places, MidpointRounding.AwayFromZero);
        return rounded + new decimal(0, 0, 0, false, (byte)places);
    }

    /// <summary>A score from the engine (a <see cref="double"/>) as a decimal, to the 15 significant digits a double
    /// carries, so <c>0.16000000000000003</c> is <c>0.16</c>.</summary>
    public static decimal FromScore(double value) => decimal.Parse(value.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>A value for a message: at least 2 decimal places, trailing zeros beyond them dropped (<c>0.42</c>,
    /// <c>0.30</c>, <c>0.255</c>).</summary>
    public static string Display(decimal value)
    {
        var text = value.ToString("0.00##########", CultureInfo.InvariantCulture);
        return text;
    }

    /// <summary>A UTC timestamp as stored in the artifacts (<c>2026-12-02T10:00:00Z</c>).</summary>
    public static string Timestamp(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
