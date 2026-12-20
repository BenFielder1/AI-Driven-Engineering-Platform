using System.Globalization;
using static Tevrin.Packs.Forecasting.ForecastingJson;

namespace Tevrin.Packs.Forecasting;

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
