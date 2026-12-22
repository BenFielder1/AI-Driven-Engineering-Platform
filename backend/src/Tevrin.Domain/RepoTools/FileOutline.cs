using System.Text.RegularExpressions;

namespace Tevrin.Domain.RepoTools;

/// <summary>One declaration of a file: its line (1-based) and its shortened source text.</summary>
public sealed record OutlineEntry(int Line, string Text);

/// <summary>
/// FR-629: the top-level declarations of a file, found line by line with regular expressions chosen by its extension.
/// Nothing is parsed or run, so it is a guide to where things are, not an exact list. Types of C# and Java come with their
/// members, and classes of Python with their methods, because such a file often holds a single type.
/// </summary>
public sealed record FileOutline(IReadOnlyList<OutlineEntry> Entries, bool Truncated)
{
    private const int MaxTextLength = 160;
    private const int MaxScannedLineLength = 1000;
    private const string Modifiers = "public|private|protected|internal|static|sealed|abstract|partial|readonly|ref|file|unsafe|new|final|strictfp|non-sealed|default";

    // Linear-time matching (no backtracking), so no line can make a pattern slow.
    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    private static readonly Regex CSharpOrJava = new(
        $@"^\s*(?:(?:{Modifiers})\s+)*(?:class|struct|interface|enum|record|delegate|@interface)\s+[\w@]"
        + @"|^\s*(?:public|protected|internal)\s+[^\s/]"
        + @"|^\s*private\s+[^=;(]*\("
        + @"|^namespace\s+\w",
        Options);

    private static readonly Regex TypeScript = new(
        @"^(?:export\s+)?(?:default\s+)?(?:declare\s+)?(?:abstract\s+)?(?:async\s+)?(?:function|class|interface|type|enum|namespace|module|const|let|var)[\s*]+[\w$\[{'""]"
        + @"|^export\s*(?:default\b|\*|\{)"
        + @"|^(?:module\.)?exports\b"
        + @"|^(?:describe|it|test)(?:\.\w+)?\(",
        Options);

    private static readonly Regex Python = new(@"^(?: {0,4}|\t)(?:async\s+)?(?:def|class)\s+\w|^[A-Za-z_]\w*\s*(?::[^=]+)?=[^=]", Options);

    private static readonly Regex Go = new(@"^(?:package|func|type|var|const)\b", Options);

    private static readonly Regex Rust = new(
        @"^(?:pub(?:\([^)]*\))?\s+)?(?:(?:async|const|unsafe|default|extern(?:\s+""[^""]*"")?)\s+)*(?:fn|struct|enum|union|trait|impl|mod|type|static|const)\b"
        + @"|^\s+(?:pub(?:\([^)]*\))?\s+)?(?:(?:async|const|unsafe)\s+)*fn\s+\w"
        + @"|^macro_rules!",
        Options);

    private static readonly Regex Sql = new(
        @"^\s*(?:CREATE(?:\s+OR\s+REPLACE)?|ALTER|DROP)\s+(?:(?:UNIQUE|TEMP|TEMPORARY|UNLOGGED|GLOBAL|LOCAL|MATERIALIZED|RECURSIVE)\s+)*"
        + @"(?:TABLE|VIEW|INDEX|FUNCTION|PROCEDURE|TRIGGER|TYPE|SCHEMA|SEQUENCE|EXTENSION|POLICY|ROLE|DOMAIN|DATABASE)\b",
        Options | RegexOptions.IgnoreCase);

    private static readonly Regex Markdown = new(@"^ {0,3}#{1,6}\s+\S", Options);

    /// <summary>Other files: unindented declarations of the usual keywords, section headers and lines that open a block.</summary>
    private static readonly Regex Fallback = new(
        @"^(?:\w+\s+){0,4}(?:class|interface|struct|enum|trait|object|module|protocol|extension|func|fun|fn|function|def|sub|type|namespace|resource|service|message)\s+[\w""'$]"
        + @"|^\[{1,2}[^\]]+\]{1,2}\s*$"
        + @"|^[\w""'.$@#-][^=;]*[:{]\s*$",
        Options);

    /// <summary>The declarations of <paramref name="content"/>, at most <paramref name="maxEntries"/>, within the time limit.</summary>
    public static FileOutline Of(string path, string content, TimeProvider? time = null, int maxEntries = RepoToolLimits.MaxOutlineEntries)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(content);
        time ??= TimeProvider.System;
        var started = time.GetTimestamp();
        var pattern = PatternFor(path);
        var markdown = ReferenceEquals(pattern, Markdown);
        string? fence = null;
        var entries = new List<OutlineEntry>();
        var number = 0;
        foreach (var raw in content.TrimStart('\uFEFF').Split('\n'))
        {
            number++;
            if (number % 64 == 0 && time.GetElapsedTime(started) > RepoToolLimits.OutlineTimeout)
            {
                return new FileOutline(entries, true);
            }

            var line = raw.TrimEnd();
            line = line.Length > MaxScannedLineLength ? line[..MaxScannedLineLength] : line;
            if (markdown && Fence(line) is { } marker)
            {
                // A heading inside a fenced code block is a comment of some script.
                fence = fence is null ? marker : marker == fence ? null : fence;
                continue;
            }

            if (fence is not null || line.Length == 0 || !pattern.IsMatch(line))
            {
                continue;
            }

            if (entries.Count == maxEntries)
            {
                return new FileOutline(entries, true);
            }

            entries.Add(new OutlineEntry(number, Shown(line)));
        }

        return new FileOutline(entries, false);
    }

    private static string? Fence(string line)
    {
        var text = line.TrimStart();
        return text.StartsWith("```", StringComparison.Ordinal) ? "```" : text.StartsWith("~~~", StringComparison.Ordinal) ? "~~~" : null;
    }

    private static string Shown(string line)
    {
        // The indentation stays (as at most a few spaces): it tells a member from its type.
        var text = line.TrimStart();
        var indent = new string(' ', Math.Min(8, line.Length - text.Length));
        text = text.TrimEnd('{').TrimEnd();
        return indent + (text.Length > MaxTextLength ? text[..MaxTextLength] + "…" : text);
    }

    private static Regex PatternFor(string path) => Path.GetExtension(path).ToUpperInvariant() switch
    {
        ".CS" or ".JAVA" => CSharpOrJava,
        ".TS" or ".TSX" or ".MTS" or ".CTS" or ".JS" or ".JSX" or ".MJS" or ".CJS" => TypeScript,
        ".PY" or ".PYI" => Python,
        ".GO" => Go,
        ".RS" => Rust,
        ".SQL" => Sql,
        ".MD" or ".MDX" or ".MARKDOWN" => Markdown,
        _ => Fallback,
    };
}
