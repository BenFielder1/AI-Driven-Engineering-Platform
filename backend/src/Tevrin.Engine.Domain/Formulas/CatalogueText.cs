using System.Globalization;
using System.Text.RegularExpressions;
using static Tevrin.Engine.Domain.Formulas.Def;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-511, §4.118 "Text". A <c>null</c> text argument reads as the empty string, as the packs' tolerant readers do.
/// Comparisons are ordinal unless a function says it ignores case. <c>matches</c> (FR-521) uses the non-backtracking regex
/// engine, a pattern of at most 500 characters and a 100 ms timeout (<c>FORMULA_LIMIT</c>).
/// </summary>
internal static class CatalogueText
{
    private const string G = FormulaCatalogue.TextGroup;

    private const string SkipWindows = "skip_windows";

    public static IEnumerable<FormulaFunction> Functions() =>
    [
        F(G, "lower", "lower(text)", [Text()], "string", "Lower-case (invariant).", ("lower(\"Hello\")", "\"hello\""),
            c => Str(c.Text(0).ToLowerInvariant())),
        F(G, "upper", "upper(text)", [Text()], "string", "Upper-case (invariant).", ("upper(\"Hello\")", "\"HELLO\""),
            c => Str(c.Text(0).ToUpperInvariant())),
        F(G, "trim", "trim(text)", [Text()], "string", "Without whitespace at either end.", ("trim(\"  a b \")", "\"a b\""),
            c => Str(c.Text(0).Trim())),
        F(G, "length", "length(text)", [Text()], "number", "The number of characters (UTF-16 code units); 0 for null.",
            ("length(\"hello\")", "5"), c => FormulaValue.FromNumber(c.Text(0).Length)),
        F(G, "contains", "contains(text, part)", [Text(), P("part", "string", "The text to look for.")], "boolean",
            "Whether the text contains the part (case-sensitive).", ("contains(\"Rust 2027\", \"2027\")", "true"),
            c => Bool(c.Text(0).Contains(c.Text(1), StringComparison.Ordinal))),
        F(G, "starts_with", "starts_with(text, prefix)", [Text(), P("prefix", "string", "The start to check.")], "boolean",
            "Whether the text starts with the prefix (case-sensitive).", ("starts_with(\"f12\", \"f\")", "true"),
            c => Bool(c.Text(0).StartsWith(c.Text(1), StringComparison.Ordinal))),
        F(G, "ends_with", "ends_with(text, suffix)", [Text(), P("suffix", "string", "The end to check.")], "boolean",
            "Whether the text ends with the suffix (case-sensitive).", ("ends_with(\"report.pdf\", \".pdf\")", "true"),
            c => Bool(c.Text(0).EndsWith(c.Text(1), StringComparison.Ordinal))),
        F(G, "equals_ignore_case", "equals_ignore_case(a, b)", [P("a", "string", "A text; null reads as empty."), P("b", "string", "A text; null reads as empty.")], "boolean",
            "Whether the texts are equal ignoring case, character by character (ordinal: \"Straße\" isn't \"STRASSE\") (1.1.0 §4.130).",
            ("equals_ignore_case(\"Rust\", \"RUST\")", "true"), c => Bool(string.Equals(c.Text(0), c.Text(1), StringComparison.OrdinalIgnoreCase))),
        F(G, "split", "split(text, separator)", [Text(), P("separator", "string", "A non-empty separator.")], "list",
            "The parts between separators (empty parts kept).", ("split(\"a,b,,c\", \",\")", "[\"a\",\"b\",\"\",\"c\"]"), Split),
        F(G, "join", "join(list, separator)", [P("list", "list", "Strings and numbers (null as empty)."), P("separator", "string", "Between items (none when left out).", optional: true)],
            "string", "The items joined into one string.", ("join([\"a\", 1, \"b\"], \"-\")", "\"a-1-b\""), Join),
        F(G, "truncate", "truncate(text, n)", [Text(), P("n", "number", "The most characters to keep, 0 or more.")], "string",
            "The first n characters (the whole text when it is shorter).", ("truncate(\"abcdef\", 3)", "\"abc\""),
            c => c.Text(0) is var t && c.Integer(1, 0, int.MaxValue) is var n && t.Length > n ? Str(t[..n]) : Str(t)),
        F(G, "words", "words(text)", [Text()], "number", "The number of whitespace-separated words.", ("words(\"one two  three\")", "3"),
            c => FormulaValue.FromNumber(FormulaText.Words(c.Text(0)))),
        F(G, "matches", "matches(text, pattern)", [Text(), P("pattern", "string", "A .NET regular expression of at most 500 characters (no backreferences or lookarounds).")],
            "boolean", "Whether the pattern matches somewhere in the text. Runs in linear time with a 100 ms timeout (FORMULA_LIMIT).",
            ("matches(\"order-1234\", \"^order-[0-9]+$\")", "true"), Matches),
        F(G, "normalise", "normalise(text)", [Text()], "string",
            "Curly quotes and dashes made straight, whitespace collapsed and trimmed, lower-case (0.9.0 §4.89).",
            ("normalise(\"Hello   World\")", "\"hello world\""), c => Str(FormulaText.Normalise(c.Text(0)))),
        F(G, "slug", "slug(text)", [Text()], "string",
            "Lower-case, every run of characters other than a–z and 0–9 as one '-', ends trimmed (0.9.0 §4.89).",
            ("slug(\"Why Rust? (Part 2)\")", "\"why-rust-part-2\""), c => Str(FormulaText.Slug(c.Text(0)))),
        F(G, "numbers", "numbers(text, options)",
            [Text(), P("options", "map", "{ \"skip_windows\": true } leaves out lengths of time such as \"30-day\" (0.9.0 §4.90).", optional: true)],
            "list", "The numbers in the text, in order (0.9.0 §4.80): thousands separators removed, currency symbols, % and k/m suffixes ignored.",
            ("numbers(\"Cut costs by 40% across 3 teams\")", "[40,3]"), Numbers),
        F(G, "contains_phrase", "contains_phrase(text, phrase)", [Text(), P("phrase", "string", "The phrase (trimmed).")], "boolean",
            "Whether the phrase occurs as whole words, ignoring case.", ("contains_phrase(\"A Game-Changer here\", \"game-changer\")", "true"),
            c => Bool(FormulaText.ContainsPhrase(c.Text(0), c.Text(1)))),
        F(G, "url_identity", "url_identity(url)", [P("url", "string", "The URL.")], "string",
            "The normalised URL of 0.9.0 §4.78: scheme and host lower-case, no www., fragment, tracking parameters (utm_*, ref, source, trk) or trailing '/', other parameters sorted.",
            ("url_identity(\"https://www.Example.com/jobs/123/?utm_source=li&b=2&a=1#apply\")", "\"https://example.com/jobs/123?a=1&b=2\""),
            c => Str(FormulaText.UrlIdentity(c.Text(0)))),
    ];

    private static FormulaParameterInfo Text() => P("text", "string", "The text; null reads as empty.");

    private static FormulaValue Str(string value) => FormulaValue.FromText(value);

    private static FormulaValue Bool(bool value) => FormulaValue.FromBoolean(value);

    private static FormulaValue Split(FunctionCall c)
    {
        var text = c.Text(0);
        var separator = c.Text(1);
        if (separator.Length == 0)
        {
            throw c.Fail("the separator can't be empty");
        }

        return FormulaValue.FromList(text.Split(separator).Select(Str));
    }

    private static FormulaValue Join(FunctionCall c)
    {
        var separator = c.Has(1) ? c.Text(1) : string.Empty;
        var parts = c.List(0).Select(item => item switch
        {
            FormulaString t => t.Value,
            FormulaNumber n => n.Value.ToString(CultureInfo.InvariantCulture),
            FormulaNull => string.Empty,
            _ => throw c.Fail($"argument 1 must hold only strings and numbers, but holds a {item.KindName}"),
        }).ToList();
        var length = parts.Sum(p => (long)p.Length) + ((long)separator.Length * Math.Max(0, parts.Count - 1));
        if (length > FormulaLimits.MaxStringLength)
        {
            throw FormulaException.Limit($"a string is longer than {FormulaLimits.MaxStringLength} characters", c.Position);
        }

        return Str(string.Join(separator, parts));
    }

    private static FormulaValue Matches(FunctionCall c)
    {
        var text = c.Text(0);
        var regex = c.Budget.Pattern(c.Text(1), c.Position);
        try
        {
            return Bool(regex.IsMatch(text));
        }
        catch (RegexMatchTimeoutException)
        {
            throw FormulaException.Limit("matches: the pattern took longer than " + FormulaLimits.MatchTimeout.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms", c.Position);
        }
    }

    private static FormulaValue Numbers(FunctionCall c)
    {
        var skipWindows = false;
        if (c.Has(1) && c[1] is not FormulaNull)
        {
            if (c[1] is not FormulaMap options)
            {
                throw c.Fail($"argument 2 must be a map of options, not {c[1].KindName}");
            }

            foreach (var (key, value) in options.Entries)
            {
                if (!string.Equals(key, SkipWindows, StringComparison.Ordinal))
                {
                    throw c.Fail($"unknown option \"{key}\" (the option is \"{SkipWindows}\")");
                }

                skipWindows = value is FormulaBoolean b ? b.Value : throw c.Fail($"\"{SkipWindows}\" must be true or false");
            }
        }

        return FormulaValue.FromList(FormulaText.Numbers(c.Text(0), skipWindows).Select(n => FormulaValue.FromNumber(n.Value)));
    }
}
