using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// A number found in a text (0.9.0 §4.80): <see cref="Digits"/> as written without a currency symbol or suffix (the
/// studio's and desks' form, <c>1,200</c>), <see cref="Written"/> with them (the careers form, <c>£1.2m</c>, <c>40%</c>), and
/// its <see cref="Value"/>.
/// </summary>
public sealed record TextNumber(string Digits, string Written, decimal Value);

/// <summary>
/// FR-511, §4.118: the text rules four packs copy today, moved into the engine once. Each keeps the exact behaviour of the
/// pack code it replaces (careers <c>TextNumbers</c> and <c>PostingIdentity.NormaliseUrl</c>; studio <c>StudioText</c>;
/// forecasting <c>ForecastText</c>; markets <c>MarketsText</c>), and their tests moved with it. A function's behaviour never
/// changes after release: a different behaviour is a new function.
/// </summary>
public static partial class FormulaText
{
    private static readonly string[] DroppedUrlParameters = ["ref", "source", "trk"];

    /// <summary>0.9.0 §4.80: a run of digits with an optional decimal part (thousands separators allowed), not joined to a
    /// preceding digit, <c>.</c> or <c>,</c>; an optional currency symbol before and <c>%</c>, <c>k</c> or <c>m</c> after.</summary>
    [GeneratedRegex(
        @"(?<![0-9.,])(?<currency>[£$€¥])?(?<number>[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?|[0-9]+(?:\.[0-9]+)?)(?<suffix>%|[kKmM](?![A-Za-z]))?",
        RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    /// <summary>0.9.0 §4.90: what directly follows a window length (<c>30-day</c>, <c>3 months</c>).</summary>
    [GeneratedRegex(@"\G(?:-day|\sdays|-week|\sweeks|-month|\smonths|-year|\syears)(?![A-Za-z])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex WindowSuffix();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NotSlug();

    /// <summary>
    /// 0.9.0 §4.80 (and §4.90 when <paramref name="skipWindows"/>): the numbers of <paramref name="text"/>, in order.
    /// Thousands separators are removed (<c>1,200</c> → 1200); currency symbols, <c>%</c> and words around a number are
    /// ignored, and <c>k</c>/<c>m</c> aren't expanded (<c>£1.2m</c> → 1.2). A digit run joined to a preceding digit, <c>.</c>
    /// or <c>,</c> isn't a new number. With <paramref name="skipWindows"/>, a number directly followed by <c>-day</c>,
    /// <c> days</c>, <c>-week</c>, <c> weeks</c>, <c>-month</c>, <c> months</c>, <c>-year</c> or <c> years</c> is a length of
    /// time, not a claim, and is left out.
    /// </summary>
    public static IReadOnlyList<TextNumber> Numbers(string? text, bool skipWindows = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var found = new List<TextNumber>();
        foreach (Match match in Number().Matches(text))
        {
            var digits = match.Groups["number"];
            if (skipWindows && WindowSuffix().IsMatch(text, digits.Index + digits.Length))
            {
                continue;
            }

            // A run of digits too long for a decimal (29+ significant digits) isn't a number a claim could cite: skipped.
            if (decimal.TryParse(
                digits.Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            {
                found.Add(new TextNumber(digits.Value, match.Value, value));
            }
        }

        return found;
    }

    /// <summary>0.9.0 §4.89: curly quotes and dashes made straight, whitespace collapsed (and trimmed), lower-case.</summary>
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

    /// <summary>0.9.0 §4.89 V1: lower-case, characters other than <c>a-z0-9</c> as <c>-</c>, repeats collapsed, ends
    /// trimmed.</summary>
    public static string Slug(string? text) =>
        NotSlug().Replace((text ?? string.Empty).ToLowerInvariant(), "-").Trim('-');

    /// <summary>Whitespace-separated words.</summary>
    public static int Words(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>
    /// Whether <paramref name="phrase"/> (trimmed) occurs in <paramref name="text"/> as whole words, case-insensitively: the
    /// characters either side of a match aren't letters or digits. An empty phrase never occurs.
    /// </summary>
    public static bool ContainsPhrase(string? text, string? phrase)
    {
        var needle = phrase?.Trim();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle))
        {
            return false;
        }

        var at = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        while (at >= 0)
        {
            var end = at + needle.Length;
            var startsWord = at == 0 || !char.IsLetterOrDigit(text[at - 1]) || !char.IsLetterOrDigit(needle[0]);
            var endsWord = end == text.Length || !char.IsLetterOrDigit(text[end]) || !char.IsLetterOrDigit(needle[^1]);
            if (startsWord && endsWord)
            {
                return true;
            }

            at = text.IndexOf(needle, at + 1, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// 0.9.0 §4.78: a URL's identity. Lower-case the scheme and host and drop a leading <c>www.</c>; drop the fragment, the
    /// query parameters <c>utm_*</c>, <c>ref</c>, <c>source</c> and <c>trk</c>, and a trailing <c>/</c>; sort the remaining
    /// query parameters. A URL that isn't absolute is its trimmed text.
    /// </summary>
    public static string UrlIdentity(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var text = url.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            return text;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        var port = uri.IsDefaultPort ? string.Empty : ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
        var path = uri.AbsolutePath.TrimEnd('/');
        var parameters = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !DroppedUrlParameter(p.Split('=', 2)[0]))
            .Order(StringComparer.Ordinal)
            .ToList();
        var query = parameters.Count == 0 ? string.Empty : "?" + string.Join('&', parameters);
        return $"{uri.Scheme.ToLowerInvariant()}://{host}{port}{path}{query}";
    }

    private static bool DroppedUrlParameter(string name) =>
        name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
        || DroppedUrlParameters.Contains(name, StringComparer.OrdinalIgnoreCase);
}
