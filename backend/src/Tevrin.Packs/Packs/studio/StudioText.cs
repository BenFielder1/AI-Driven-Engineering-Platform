using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tevrin.Packs.Studio;

/// <summary>A number found in a text: its digits as written (<see cref="Raw"/>, without a currency symbol or suffix, for
/// messages) and its value.</summary>
public sealed record StudioNumber(string Raw, decimal Value);

/// <summary>
/// The studio's text rules: §4.89's normalisation and topic slug, the §4.80 number rule (a run of digits with an optional
/// decimal part, thousands separators removed, currency symbols, <c>%</c> and suffixes ignored, values compared as
/// numbers), §4.90's window-length exception (S3, S4, P2), word counts and banned phrases.
/// </summary>
public static partial class StudioText
{
    [GeneratedRegex(@"(?<![0-9.,])[£$€¥]?(?<number>[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?|[0-9]+(?:\.[0-9]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    /// <summary>§4.90: what directly follows a window length (<c>30-day</c>, <c>3 months</c>), after any <c>%</c>.</summary>
    [GeneratedRegex(@"\G(?:-day|\sdays|-week|\sweeks|-month|\smonths|-year|\syears)(?![A-Za-z])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WindowSuffix();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NotSlug();

    /// <summary>
    /// §4.89: collapse whitespace (trimmed), make curly quotes and dashes straight, and lower-case.
    /// </summary>
    public static string Normalise(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c switch
            {
                '‘' or '’' or '‚' or '‛' or '′' => '\'',
                '“' or '”' or '„' or '‟' or '″' => '"',
                '‐' or '‑' or '‒' or '–' or '—' or '―' or '−' => '-',
                _ => c,
            });
        }

        return Whitespace().Replace(builder.ToString(), " ").Trim().ToLowerInvariant();
    }

    /// <summary>§4.89 V1: lower-case, characters other than <c>a-z0-9</c> as <c>-</c>, repeats collapsed, ends trimmed.</summary>
    public static string Slug(string? text) =>
        NotSlug().Replace((text ?? string.Empty).ToLowerInvariant(), "-").Trim('-');

    /// <summary>The numbers of <paramref name="text"/>, in order (§4.80; every number, window lengths included).</summary>
    public static IReadOnlyList<StudioNumber> Numbers(string? text) => Find(text, skipWindows: false);

    /// <summary>§4.90: the numbers of <paramref name="text"/> that aren't window lengths (S3, S4, P2).</summary>
    public static IReadOnlyList<StudioNumber> NumbersOutsideWindows(string? text) => Find(text, skipWindows: true);

    /// <summary>The set of values of every number in <paramref name="texts"/> (§4.80).</summary>
    public static HashSet<decimal> Values(IEnumerable<string?> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        return [.. texts.SelectMany(Numbers).Select(n => n.Value)];
    }

    /// <summary>The numbers of <paramref name="numbers"/> whose value isn't in <paramref name="allowed"/>, each value
    /// once, in order.</summary>
    public static IReadOnlyList<StudioNumber> Unsupported(IEnumerable<StudioNumber> numbers, IReadOnlySet<decimal> allowed)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        ArgumentNullException.ThrowIfNull(allowed);
        var seen = new HashSet<decimal>();
        return [.. numbers.Where(n => !allowed.Contains(n.Value) && seen.Add(n.Value))];
    }

    /// <summary>Whitespace-separated words.</summary>
    public static int Words(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>§4.90 S6, §4.91 P3: the first banned phrase in <paramref name="text"/> (case-insensitive), or <c>null</c>.</summary>
    public static string? BannedPhraseIn(string? text, IEnumerable<string> bannedPhrases)
    {
        ArgumentNullException.ThrowIfNull(bannedPhrases);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return bannedPhrases.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && text.Contains(p.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A fact id's number (<c>f12</c> → 12), for id order; ids that aren't <c>f&lt;n&gt;</c> sort last.</summary>
    public static int FactOrder(string id) =>
        id is { Length: > 1 } && id[0] == 'f' && int.TryParse(id.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;

    private static List<StudioNumber> Find(string? text, bool skipWindows)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var found = new List<StudioNumber>();
        foreach (Match match in Number().Matches(text))
        {
            var group = match.Groups["number"];
            var end = match.Index + match.Length;
            if (skipWindows && WindowSuffix().IsMatch(text, end))
            {
                continue;
            }

            found.Add(new StudioNumber(
                group.Value,
                decimal.Parse(group.Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)));
        }

        return found;
    }
}
