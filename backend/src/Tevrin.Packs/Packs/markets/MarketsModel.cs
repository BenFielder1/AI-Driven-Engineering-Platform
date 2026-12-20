using System.Text.Json;
using static Tevrin.Packs.Markets.MarketsJson;

namespace Tevrin.Packs.Markets;

/// <summary>§5.4: one pasted news item of <c>research_request.news</c> (as §5.3).</summary>
public sealed record NewsItem(string Id, string? Title, string Text, string? PublishedAt);

/// <summary>§4.99, §5.4: <c>research_request</c>: the symbol, the optional sector, pasted news and notes.</summary>
public sealed record ResearchRequest(string Symbol, string? Sector, IReadOnlyList<NewsItem> News, string? Notes)
{
    public static ResearchRequest Read(string json)
    {
        using var document = Parse(json, MarketsArtifacts.ResearchRequest);
        var root = document.RootElement;
        return new(
            (Str(root, "symbol") ?? string.Empty).Trim().ToUpperInvariant(),
            Str(root, "sector") is { Length: > 0 } sector ? sector.Trim() : null,
            [.. Arr(root, "news").Select(n => new NewsItem(Str(n, "id") ?? string.Empty, Str(n, "title"), Str(n, "text") ?? string.Empty, Str(n, "publishedAt")))],
            Str(root, "notes"));
    }
}

/// <summary>§4.98: one grounded point: its text and refs (<c>price:&lt;field&gt;</c>, <c>news:&lt;id&gt;</c>, or in a
/// rebuttal <c>case:&lt;n&gt;</c>).</summary>
public sealed record GroundedPoint(string Text, IReadOnlyList<string> Refs)
{
    /// <summary>The <c>points</c> of a <c>scan</c>, a case or a rebuttal.</summary>
    public static IReadOnlyList<GroundedPoint> ReadPoints(string json, string artifact)
    {
        using var document = Parse(json, artifact);
        return Points(document.RootElement);
    }

    internal static IReadOnlyList<GroundedPoint> Points(JsonElement root) =>
        [.. Arr(root, "points").Select(p => new GroundedPoint(Str(p, "text") ?? string.Empty, Strings(p, "refs")))];
}

/// <summary>§5.4: <c>decision_record</c>, as <c>markets.grade</c> reads it.</summary>
public sealed record DecisionRecord(string Action, string Symbol, decimal EntryClose, DateOnly EntryDate, decimal UpProbability)
{
    public static DecisionRecord Read(string json)
    {
        using var document = Parse(json, MarketsArtifacts.DecisionRecord);
        var root = document.RootElement;
        return new(
            Str(root, "action") ?? string.Empty,
            Str(root, "symbol") ?? string.Empty,
            Num(root, "entryClose") ?? throw new FormatException("decision_record has no entryClose."),
            ReadDate(Str(root, "entryDate")) ?? throw new FormatException("decision_record has no entryDate (yyyy-MM-dd)."),
            Num(root, "upProbability") ?? 0);
    }
}
