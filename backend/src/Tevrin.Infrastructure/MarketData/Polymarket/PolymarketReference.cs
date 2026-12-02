using System.Text.RegularExpressions;

namespace Tevrin.Infrastructure.MarketData.Polymarket;

/// <summary>What a forecast request's <c>market</c> names: a bare slug (a market's, else an event's), a market, or an
/// event (§4.93).</summary>
public enum PolymarketReferenceKind
{
    Slug = 0,
    Market = 1,
    Event = 2,
}

/// <summary>
/// FR-408, §4.93: a market reference parsed from a slug or a <c>polymarket.com</c> URL:
/// <list type="bullet">
/// <item><c>&lt;slug&gt;</c>: a market slug, else an event slug;</item>
/// <item><c>polymarket.com/market/&lt;m&gt;</c> and <c>polymarket.com/event/&lt;e&gt;/&lt;m&gt;</c>: market <c>m</c>;</item>
/// <item><c>polymarket.com/event/&lt;e&gt;</c>: event <c>e</c>.</item>
/// </list>
/// The scheme and <c>www.</c> are optional; a query or fragment is ignored. Any other host or path isn't a reference.
/// </summary>
public sealed partial record PolymarketReference(PolymarketReferenceKind Kind, string Slug, string? EventSlug)
{
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,199}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();

    /// <summary>The reference <paramref name="text"/> names, or <c>null</c> when it isn't a slug or a Polymarket market or
    /// event URL.</summary>
    public static PolymarketReference? Parse(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return null;
        }

        if (IsSlug(value))
        {
            return new(PolymarketReferenceKind.Slug, value, null);
        }

        var withScheme = value.Contains("://", StringComparison.Ordinal) ? value : "https://" + value;
        if (!Uri.TryCreate(withScheme, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.Host.ToLowerInvariant() is not ("polymarket.com" or "www.polymarket.com"))
        {
            return null;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        return segments switch
        {
            ["market", var m] when IsSlug(m) => new(PolymarketReferenceKind.Market, m, null),
            ["event", var e] when IsSlug(e) => new(PolymarketReferenceKind.Event, e, e),
            ["event", var e, var m] when IsSlug(e) && IsSlug(m) => new(PolymarketReferenceKind.Market, m, e),
            _ => null,
        };
    }

    private static bool IsSlug(string value) => SlugPattern().IsMatch(value);
}
