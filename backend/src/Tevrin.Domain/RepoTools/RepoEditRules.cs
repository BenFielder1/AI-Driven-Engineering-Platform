using System.Text;
using System.Text.RegularExpressions;
using Tevrin.Domain.Execution;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.RepoTools;

/// <summary>
/// FR-630: the files a step's agent may change: exactly the paths the step declares (D18: exact matching), minus those
/// agents never write even when declared: unsafe paths, the project rules folders and whatever <c>refusal</c> refuses
/// (e.g. a data pack's immutable migrations, FR-125).
/// </summary>
public sealed class RepoEditScope
{
    private readonly HashSet<string> _declared;
    private readonly Func<string, string?>? _refusal;

    /// <param name="declaredPaths">The step's declared files; they are normalised.</param>
    /// <param name="refusal">Given a normalised declared path, the reason it can't be changed, or <c>null</c>.</param>
    public RepoEditScope(IEnumerable<string> declaredPaths, Func<string, string?>? refusal = null)
    {
        ArgumentNullException.ThrowIfNull(declaredPaths);
        _declared = declaredPaths.Select(PathRules.Normalize).ToHashSet(StringComparer.Ordinal);
        _refusal = refusal;
    }

    public IReadOnlyCollection<string> DeclaredPaths => _declared;

    /// <summary>Why <paramref name="normalisedPath"/> can't be changed, or <c>null</c> when it can.</summary>
    public DomainError? Check(string normalisedPath)
    {
        ArgumentNullException.ThrowIfNull(normalisedPath);
        if (PathRules.IsUnsafe(normalisedPath))
        {
            return RepoToolPaths.Unsafe(normalisedPath, edit: true);
        }

        if (PathRules.RulesDirectoryOf(normalisedPath) is { } rules)
        {
            return new DomainError(RepoToolErrors.ProtectedPath, $"'{normalisedPath}' is under {rules}, which agents never write. Nothing was changed.");
        }

        if (!_declared.Contains(normalisedPath))
        {
            return new DomainError(
                RepoToolErrors.NotDeclared,
                $"'{normalisedPath}' is not a file this step declares, so it can't be changed. Nothing was changed. If the step needs it, say so in your final notes.");
        }

        return _refusal?.Invoke(normalisedPath) is { } reason
            ? new DomainError(RepoToolErrors.ProtectedPath, $"'{normalisedPath}' can't be changed: {reason} Nothing was changed.")
            : null;
    }
}

/// <summary>
/// FR-630: the pure rules of the edit tools. The model only ever sees redacted text (<see cref="SecretScanner.Redact"/>), so
/// a passage is looked for in the redacted text, an edit never uncovers a secret or changes part of its line (whole lines may
/// be replaced, to remove it), and the redaction marker is never written into a file that doesn't already hold it.
/// </summary>
public static partial class RepoEdits
{
    [GeneratedRegex(@"\[REDACTED:[A-Za-z0-9_]+\]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex RedactionMarker();

    /// <summary>
    /// <paramref name="content"/> with the one occurrence of <paramref name="oldText"/> replaced. Line endings compare as
    /// <c>\n</c>, and the new text takes those of the place it goes to; everything else stays byte for byte.
    /// </summary>
    public static Result<string> Replace(string content, string oldText, string newText)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrEmpty(oldText);
        ArgumentNullException.ThrowIfNull(newText);
        var file = Lines.Of(content);
        var redacted = SecretScanner.Redact(file.Text);
        var passage = ToLf(oldText);
        var replacement = ToLf(newText);
        var (count, at) = Occurrences(redacted, passage);
        if (count != 1)
        {
            return Result.Failure<string>(count == 0
                ? new DomainError(RepoToolErrors.PassageNotFound, "'oldText' does not occur in the file. Read the file again and copy the passage exactly, whitespace included. Nothing was changed.")
                : new DomainError(RepoToolErrors.PassageNotUnique, $"'oldText' occurs {count} times in the file; it must occur exactly once. Include more surrounding lines. Nothing was changed."));
        }

        var redactedLines = redacted.Split('\n');
        var start = Position(redacted, at);
        var end = Position(redacted, at + passage.Length);
        if (file.Offset(start, redactedLines) is not { } from
            || file.Offset(end, redactedLines) is not { } to
            || MarkerCount(replacement) > MarkerCount(content[from..to]))
        {
            return Result.Failure<string>(Redacted());
        }

        var result = string.Concat(content.AsSpan(0, from), replacement.Replace("\n", file.NewLineAt(start.Line), StringComparison.Ordinal), content.AsSpan(to));

        // The text around the passage must stay exactly as redacted as it was: joining or splitting text next to a secret
        // could otherwise stop its pattern from matching and show it on the next read.
        var expected = string.Concat(redacted.AsSpan(0, at), SecretScanner.Redact(replacement), redacted.AsSpan(at + passage.Length));
        return string.Equals(SecretScanner.Redact(ToLf(result)), expected, StringComparison.Ordinal)
            ? Result.Success(result)
            : Result.Failure<string>(Redacted());
    }

    /// <summary>
    /// The new text of a whole file that held <paramref name="existing"/>, with that file's byte order mark and line endings
    /// (the more common kind when they are mixed). Without a line break in the old text, <paramref name="content"/> keeps its own.
    /// </summary>
    public static string Rewrite(string content, string existing)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(existing);
        const char Mark = '\uFEFF';
        var breaks = existing.AsSpan().Count('\n');
        var text = content;
        if (breaks > 0)
        {
            text = ToLf(content);
            text = existing.AsSpan().Count("\r\n") * 2 > breaks ? text.Replace("\n", "\r\n", StringComparison.Ordinal) : text;
        }

        return existing.StartsWith(Mark) && !text.StartsWith(Mark) ? Mark + text : text;
    }

    /// <summary>
    /// Why <paramref name="content"/> can't be the new text of a file that holds <paramref name="existing"/> (<c>null</c>: a
    /// new file), or <c>null</c>: it isn't text, is too large, or holds a redaction marker the file doesn't.
    /// </summary>
    public static DomainError? CheckContent(string content, string? existing)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Contains('\0', StringComparison.Ordinal))
        {
            return new DomainError(RepoToolErrors.InvalidArgument, "The content must be text (it holds a NUL character). Nothing was changed.");
        }

        if (Encoding.UTF8.GetByteCount(content) > RepoToolLimits.MaxEditableFileBytes)
        {
            return new DomainError(RepoToolErrors.FileTooLarge, $"The file would be larger than {RepoToolLimits.MaxEditableFileBytes / 1024} KB. Nothing was changed.");
        }

        return MarkerCount(content) > MarkerCount(existing ?? string.Empty) ? Redacted() : null;
    }

    private static DomainError Redacted() => new(
        RepoToolErrors.RedactedText,
        "The change touches part of a redacted secret or would write a [REDACTED:...] marker into the file. Edit lines without one, or replace the secret's whole lines with text that reads the value from configuration. Nothing was changed.");

    private static int MarkerCount(string text) => RedactionMarker().Count(text);

    private static string ToLf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>How often <paramref name="passage"/> occurs (overlaps count: each is a different place), and the first place.</summary>
    private static (int Count, int First) Occurrences(string text, string passage)
    {
        var count = 0;
        var first = -1;
        for (var i = text.IndexOf(passage, StringComparison.Ordinal); i >= 0; i = i + 1 < text.Length ? text.IndexOf(passage, i + 1, StringComparison.Ordinal) : -1)
        {
            first = first < 0 ? i : first;
            count++;
        }

        return (count, first);
    }

    private static (int Line, int Column) Position(string text, int offset)
    {
        var before = text.AsSpan(0, offset);
        return (before.Count('\n'), offset - (before.LastIndexOf('\n') + 1));
    }

    /// <summary>The lines of a file with where each starts and how it ends, so a place in the shown text maps back to the file.</summary>
    private sealed record Lines(IReadOnlyList<(string Text, int Start, string End)> Items)
    {
        public string Text => string.Join('\n', Items.Select(i => i.Text));

        public static Lines Of(string content)
        {
            var items = new List<(string, int, string)>();
            var start = 0;
            while (true)
            {
                var lf = content.IndexOf('\n', start);
                if (lf < 0)
                {
                    items.Add((content[start..], start, string.Empty));
                    return new Lines(items);
                }

                var crlf = lf > start && content[lf - 1] == '\r';
                items.Add((content[start..(crlf ? lf - 1 : lf)], start, crlf ? "\r\n" : "\n"));
                start = lf + 1;
            }
        }

        public string NewLineAt(int line) =>
            Items[line].End is { Length: > 0 } end ? end : Items[0].End is { Length: > 0 } first ? first : "\n";

        /// <summary>The place in the file, or <c>null</c> inside a redacted line (only its two ends are known).</summary>
        public int? Offset((int Line, int Column) position, string[] redactedLines)
        {
            var (text, start, _) = Items[position.Line];
            var shown = redactedLines[position.Line];
            if (string.Equals(text, shown, StringComparison.Ordinal) || position.Column == 0)
            {
                return start + position.Column;
            }

            return position.Column == shown.Length ? start + text.Length : null;
        }
    }
}
