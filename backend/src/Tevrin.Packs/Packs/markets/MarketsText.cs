using System.Globalization;
using System.Text.RegularExpressions;

namespace Tevrin.Packs.Markets;

/// <summary>A number found in a text: its digits as written (for messages) and its value.</summary>
public sealed record TextNumber(string Raw, decimal Value);

/// <summary>
/// The grounding number rules §4.98 shares with the studio (a pack can't reference another pack, so they're repeated
/// here): the §4.80 number rule (a run of digits with an optional decimal part, thousands separators removed, currency
/// symbols, signs and <c>%</c> ignored, values compared as numbers), and §4.90's S3 window exception (a number directly
/// followed by <c>-day</c>, <c> days</c>, <c>-week</c>, <c> weeks</c>, <c>-month</c>, <c> months</c>, <c>-year</c> or
/// <c> years</c> isn't a claim).
/// </summary>
public static partial class MarketsText
{
    [GeneratedRegex(@"(?<![0-9.,])[£$€¥]?(?<number>[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?|[0-9]+(?:\.[0-9]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"\G(?:-day|\sdays|-week|\sweeks|-month|\smonths|-year|\syears)(?![A-Za-z])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WindowSuffix();

    /// <summary>Every number of <paramref name="text"/>, in order (window lengths included).</summary>
    public static IReadOnlyList<TextNumber> Numbers(string? text) => Find(text, skipWindows: false);

    /// <summary>§4.90 S3: the numbers of <paramref name="text"/> that aren't window lengths.</summary>
    public static IReadOnlyList<TextNumber> NumbersOutsideWindows(string? text) => Find(text, skipWindows: true);

    /// <summary>The numbers of <paramref name="numbers"/> whose value isn't in <paramref name="allowed"/>, each value once,
    /// in order.</summary>
    public static IReadOnlyList<TextNumber> Unsupported(IEnumerable<TextNumber> numbers, IReadOnlySet<decimal> allowed)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        ArgumentNullException.ThrowIfNull(allowed);
        var seen = new HashSet<decimal>();
        return [.. numbers.Where(n => !allowed.Contains(n.Value) && seen.Add(n.Value))];
    }

    private static List<TextNumber> Find(string? text, bool skipWindows)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var found = new List<TextNumber>();
        foreach (Match match in Number().Matches(text))
        {
            var group = match.Groups["number"];
            if (skipWindows && WindowSuffix().IsMatch(text, match.Index + match.Length))
            {
                continue;
            }

            found.Add(new TextNumber(
                group.Value,
                decimal.Parse(group.Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)));
        }

        return found;
    }
}
