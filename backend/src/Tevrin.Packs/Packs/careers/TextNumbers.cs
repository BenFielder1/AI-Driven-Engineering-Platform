using System.Globalization;
using System.Text.RegularExpressions;

namespace Tevrin.Packs.Careers;

/// <summary>A number found in a text: as written (<see cref="Raw"/>, with any currency symbol and <c>%</c>/<c>k</c>/<c>m</c>
/// suffix, for messages) and its value.</summary>
public sealed record TextNumber(string Raw, decimal Value);

/// <summary>
/// §4.80 "Numbers" (T5, L1): a number is a run of digits with an optional decimal part, after removing thousands
/// separators (<c>1,200</c> → 1200). Currency symbols, <c>%</c> and words around it are ignored, and <c>k</c>/<c>m</c>
/// suffixes aren't expanded, so <c>£1.2m</c> gives 1.2. Years count. Values compare as numbers (<c>1.20</c> = <c>1.2</c>).
/// A digit run joined to a preceding digit, <c>.</c> or <c>,</c> isn't a new number (<c>1,2</c> gives 1 only).
/// </summary>
public static partial class TextNumbers
{
    [GeneratedRegex(
        @"(?<![0-9.,])(?<currency>[£$€¥])?(?<number>[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?|[0-9]+(?:\.[0-9]+)?)(?<suffix>%|[kKmM](?![A-Za-z]))?",
        RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    /// <summary>The numbers of <paramref name="text"/>, in order.</summary>
    public static IReadOnlyList<TextNumber> In(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        return [.. Number().Matches(text).Select(m => new TextNumber(
            m.Value,
            decimal.Parse(m.Groups["number"].Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)))];
    }

    /// <summary>The set of values in <paramref name="texts"/>.</summary>
    public static HashSet<decimal> Values(IEnumerable<string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        return [.. texts.SelectMany(In).Select(n => n.Value)];
    }

    /// <summary>The numbers of <paramref name="text"/> whose value isn't in <paramref name="allowed"/>, each value once, in
    /// order.</summary>
    public static IReadOnlyList<TextNumber> Unsupported(string? text, IReadOnlySet<decimal> allowed)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        var seen = new HashSet<decimal>();
        return [.. In(text).Where(n => !allowed.Contains(n.Value) && seen.Add(n.Value))];
    }
}
