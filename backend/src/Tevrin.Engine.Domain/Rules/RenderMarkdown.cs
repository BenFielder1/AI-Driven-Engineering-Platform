using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-618 (1.1.0, §4.129): the Markdown safety of a template rule's document. <see cref="Escape"/> is how a value is
/// inserted in a <c>markdown</c> template: the Markdown control characters (<c>\ ` * _ [ ] # | ~</c>, and <c>- + =</c> or a
/// number's <c>.</c>/<c>)</c> that would start a list or heading) backslash-escaped, HTML's <c>&amp; &lt; &gt;</c> as
/// entities, and line breaks as spaces. <see cref="WithoutHtml"/> is what <c>md(formula)</c> inserts: the Markdown as it
/// is, with every <c>&lt;</c> an entity so no raw HTML gets through. <see cref="KeepSafeLinks"/> runs on the whole
/// document: a link, image, autolink or link reference whose destination isn't <c>https:</c>, <c>http:</c> or
/// <c>mailto:</c> (after entities and escapes are decoded, and whitespace dropped) keeps its text but loses the link.
/// </summary>
public static partial class RenderMarkdown
{
    private static readonly string[] AllowedSchemes = ["https:", "http:", "mailto:"];

    /// <summary>A value as Markdown text: escaped, entities for HTML, line breaks as spaces.</summary>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '\r' when i + 1 < text.Length && text[i + 1] == '\n':
                    builder.Append(' ');
                    i++;
                    break;
                case '\r' or '\n' or '\u2028' or '\u2029' or '\u0085':
                    builder.Append(' ');
                    break;
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '\\' or '`' or '*' or '_' or '[' or ']' or '#' or '|' or '~':
                    builder.Append('\\').Append(c);
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        // What would start a list item (a marker then a space), a thematic break or a setext heading at the start of a
        // line; "0.4" or "-2" stays as it is.
        var escaped = builder.ToString();
        if (escaped.Length > 0 && escaped[0] is '-' or '+' or '='
            && (escaped.Length == 1 || char.IsWhiteSpace(escaped[1]) || escaped.All(c => c == escaped[0] || c == ' ')))
        {
            return "\\" + escaped;
        }

        return LeadingOrdinal().Replace(escaped, "${digits}\\${mark}", 1);
    }

    /// <summary><c>md(formula)</c>: Markdown as it is, with no raw HTML (every <c>&lt;</c> as <c>&amp;lt;</c>).</summary>
    public static string WithoutHtml(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        return markdown.Replace("<", "&lt;", StringComparison.Ordinal);
    }

    /// <summary>
    /// The document with every link whose destination isn't https, http or mailto reduced to its text, then
    /// <see cref="NeutraliseSchemes"/>: the link patterns can't follow every CommonMark form (nested brackets, nested
    /// parentheses, an image inside a link, a reference destination on the next line), so a dangerous scheme left anywhere
    /// is broken as well.
    /// </summary>
    public static string KeepSafeLinks(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var text = InlineLink().Replace(markdown, m => IsAllowed(m.Groups["dest"].Value) ? m.Value : m.Groups["text"].Value);
        text = Autolink().Replace(text, m => IsAllowed(m.Groups["url"].Value) ? m.Value : m.Groups["url"].Value);
        text = Reference().Replace(text, m => IsAllowed(m.Groups["dest"].Value) ? m.Value : string.Empty);
        return NeutraliseSchemes(text);
    }

    /// <summary>Text written into a Markdown artifact as it is (a <c>format: text</c> template's stage output): no raw HTML
    /// (<see cref="WithoutHtml"/>), then <see cref="KeepSafeLinks"/>.</summary>
    public static string Safe(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return KeepSafeLinks(WithoutHtml(text));
    }

    /// <summary>The schemes a browser would run or load inline, broken wherever they appear.</summary>
    private static readonly string[] DangerousSchemes = ["javascript", "vbscript", "data"];

    /// <summary>The character put before the colon of a dangerous scheme: a word joiner, invisible, which no decoder
    /// removes and which can't be part of a scheme, so the link becomes a harmless relative one.</summary>
    public const char SchemeBreak = '\u2060';

    /// <summary>
    /// Every <c>javascript:</c>, <c>vbscript:</c> and <c>data:</c> in <paramref name="markdown"/> broken by
    /// <see cref="SchemeBreak"/> before its colon, however it is written: any case, with whitespace or control characters
    /// between its letters, backslash escapes, HTML entities (<c>&amp;#106;</c>, <c>&amp;#x6A;</c>, <c>&amp;colon;</c>,
    /// <c>&amp;Tab;</c>) or percent-encoding (<c>%6A</c>). Only characters are added, so no new scheme can form.
    /// </summary>
    public static string NeutraliseSchemes(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var decoded = Decode(markdown);
        var breaks = new SortedSet<int>();
        for (var i = 0; i < decoded.Count; i++)
        {
            if (decoded[i].Char != ':')
            {
                continue;
            }

            foreach (var scheme in DangerousSchemes)
            {
                if (i >= scheme.Length && Enumerable.Range(0, scheme.Length).All(k => decoded[i - scheme.Length + k].Char == scheme[k]))
                {
                    breaks.Add(decoded[i].Start);
                }
            }
        }

        if (breaks.Count == 0)
        {
            return markdown;
        }

        var builder = new StringBuilder(markdown.Length + breaks.Count);
        var at = 0;
        foreach (var position in breaks)
        {
            builder.Append(markdown, at, position - at).Append(SchemeBreak);
            at = position;
        }

        return builder.Append(markdown, at, markdown.Length - at).ToString();
    }

    /// <summary>The text as a browser would read a URL in it: each meaningful character, lower-cased, with where it
    /// starts in the source. Whitespace, control characters and escaping backslashes are dropped; an entity or a
    /// percent-encoded ASCII byte is one character.</summary>
    private static List<(char Char, int Start)> Decode(string text)
    {
        var chars = new List<(char, int)>(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' || char.IsWhiteSpace(c) || char.IsControl(c))
            {
                i++;
                continue;
            }

            if (c == '&' && EntityAt(text, i) is { } entity)
            {
                if (!char.IsWhiteSpace(entity.Char) && !char.IsControl(entity.Char))
                {
                    chars.Add((char.ToLowerInvariant(entity.Char), i));
                }

                i += entity.Length;
                continue;
            }

            if (c == '%' && i + 2 < text.Length && Uri.IsHexDigit(text[i + 1]) && Uri.IsHexDigit(text[i + 2])
                && (char)Convert.ToInt32(text.Substring(i + 1, 2), 16) is var b && b < 0x80)
            {
                if (!char.IsWhiteSpace(b) && !char.IsControl(b))
                {
                    chars.Add((char.ToLowerInvariant(b), i));
                }

                i += 3;
                continue;
            }

            chars.Add((char.ToLowerInvariant(c), i));
            i++;
        }

        return chars;
    }

    /// <summary>The HTML entity at <paramref name="start"/> (numeric, with or without its <c>;</c>, or named) as one
    /// character and its length, or <c>null</c>.</summary>
    private static (char Char, int Length)? EntityAt(string text, int start)
    {
        var match = Entity().Match(text, start);
        if (!match.Success || match.Index != start)
        {
            return null;
        }

        if (match.Groups["dec"].Success || match.Groups["hex"].Success)
        {
            var number = match.Groups["dec"].Success
                ? long.TryParse(match.Groups["dec"].Value, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : -1
                : long.TryParse(match.Groups["hex"].Value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : -1;
            return number is >= 0 and < 0x10000 ? ((char)number, match.Length) : ('\uFFFD', match.Length);
        }

        var name = match.Groups["name"].Value;
        if (NamedEntities.TryGetValue(name, out var named))
        {
            return (named, match.Length);
        }

        var decoded = WebUtility.HtmlDecode(match.Value);
        return decoded.Length == 1 && !string.Equals(decoded, match.Value, StringComparison.Ordinal) ? (decoded[0], match.Length) : null;
    }

    /// <summary>The HTML5 named entities that matter in a scheme which <c>WebUtility.HtmlDecode</c> doesn't know.</summary>
    private static readonly Dictionary<string, char> NamedEntities = new(StringComparer.Ordinal)
    {
        ["colon"] = ':',
        ["Tab"] = '\t',
        ["NewLine"] = '\n',
    };

    [GeneratedRegex("""&(?:#(?<dec>[0-9]{1,10});?|#[xX](?<hex>[0-9a-fA-F]{1,8});?|(?<name>[A-Za-z][A-Za-z0-9]{1,31});)""", RegexOptions.CultureInvariant)]
    private static partial Regex Entity();

    /// <summary>Whether a link destination is https, http or mailto, as a browser would read it.</summary>
    public static bool IsAllowed(string destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var value = destination.Trim();
        if (value.StartsWith('<') && value.EndsWith('>'))
        {
            value = value[1..^1];
        }

        value = WebUtility.HtmlDecode(BackslashEscape().Replace(value, "$1"));
        var plain = new StringBuilder(value.Length);
        foreach (var c in value.Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c)))
        {
            plain.Append(c);
        }

        var url = plain.ToString();
        return AllowedSchemes.Any(s => url.StartsWith(s, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"^(?<digits>[0-9]{1,9})(?<mark>[.)])(?=\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingOrdinal();

    /// <summary><c>[text](dest "title")</c> and <c>![alt](dest)</c>, the destination plain or in angle brackets.</summary>
    [GeneratedRegex(
        """!?\[(?<text>(?:\\.|[^\[\]\\])*)\]\(\s*(?<dest><[^<>\n]*>|(?:\\.|[^\s()\\]|\((?:\\.|[^\s()\\])*\))*)(?:\s+(?:"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|\((?:\\.|[^()\\])*\)))?\s*\)""",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex InlineLink();

    /// <summary><c>&lt;scheme:…&gt;</c>.</summary>
    [GeneratedRegex("<(?<url>[A-Za-z][A-Za-z0-9+.-]{1,31}:[^<>\\s]*)>", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Autolink();

    /// <summary>A link reference definition line: <c>[label]: dest</c>.</summary>
    [GeneratedRegex("""^ {0,3}\[(?:\\.|[^\[\]\\])+\]:[ \t]*(?<dest><[^<>\n]*>|\S+)[^\n]*(?:\n|$)""", RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex Reference();

    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])", RegexOptions.CultureInvariant)]
    private static partial Regex BackslashEscape();
}
