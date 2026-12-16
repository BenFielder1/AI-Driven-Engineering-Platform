using static Tevrin.Packs.Markets.MarketsJson;

namespace Tevrin.Packs.Markets;

/// <summary>
/// §4.97: a stored <c>price_snapshot</c>, as the veto, the grounding guard and <c>markets.record</c> read it: the asset,
/// the bar count, the last close and its date, and every numeric field <see cref="PriceSnapshotRules.NumericFields"/>
/// names that isn't null (the values a <c>price:&lt;field&gt;</c> ref may cite, at their stored precision).
/// </summary>
public sealed record PriceSnapshot(
    string Symbol,
    string Class,
    bool Tradable,
    int BarCount,
    decimal? LastClose,
    DateOnly? AsOf,
    IReadOnlyDictionary<string, decimal> Fields)
{
    public static PriceSnapshot Read(string json)
    {
        using var document = Parse(json, MarketsArtifacts.PriceSnapshot);
        var root = document.RootElement;
        var asset = Obj(root, "asset");
        var fields = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var name in PriceSnapshotRules.NumericFields)
        {
            if (Num(root, name) is { } value)
            {
                fields[name] = value;
            }
        }

        return new(
            (Str(asset, "symbol") ?? string.Empty).Trim().ToUpperInvariant(),
            Str(asset, "class") ?? string.Empty,
            Bool(asset, "tradable"),
            (int)(Num(root, "barCount") ?? 0),
            Num(root, "lastClose"),
            ReadDate(Str(root, "asOf")),
            fields);
    }

    /// <summary>The value of <c>price:&lt;<paramref name="field"/>&gt;</c>, or <c>null</c> when it isn't a numeric field
    /// with a value.</summary>
    public decimal? Field(string field) => Fields.TryGetValue(field, out var value) ? value : null;
}
