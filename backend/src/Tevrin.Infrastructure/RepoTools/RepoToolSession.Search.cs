using System.Text;
using System.Text.RegularExpressions;
using Tevrin.Domain.Execution;
using Tevrin.Domain.RepoTools;

namespace Tevrin.Infrastructure.RepoTools;

/// <summary><c>search_code</c> (FR-71, FR-629).</summary>
public sealed partial class RepoToolSession
{
    private async Task<Outcome> SearchCodeAsync(string json, CancellationToken cancellationToken)
    {
        var parsed = RepoToolArguments.ParseSearchCode(json);
        if (parsed.IsFailure)
        {
            return Failed(parsed.Error!);
        }

        var args = parsed.Value;
        Regex? regex = null;
        var backtracking = false;
        if (args.Regex)
        {
            // Linear-time matching where the pattern allows it; otherwise backtracking, bounded by the search budget.
            try
            {
                regex = new Regex(args.Query, SearchRegexOptions | RegexOptions.NonBacktracking, RepoToolLimits.SearchTimeout);
            }
            catch (NotSupportedException)
            {
                backtracking = true;
            }
            catch (ArgumentException)
            {
                return Failed(RepoToolErrors.InvalidArgument, "'query' is not a valid regular expression.");
            }

            if (backtracking)
            {
                try
                {
                    regex = new Regex(args.Query, SearchRegexOptions, RepoToolLimits.SearchTimeout);
                }
                catch (ArgumentException)
                {
                    return Failed(RepoToolErrors.InvalidArgument, "'query' is not a valid regular expression.");
                }
            }
        }

        var glob = args.PathGlob is { } g ? RepoGlob.ToRegex(g) : null;
        var globOnName = args.PathGlob is { } p && !p.Contains('/', StringComparison.Ordinal);
        var started = _time.GetTimestamp();
        var matches = new List<SearchMatch>();
        var truncated = false;
        var scanned = 0;
        foreach (var (relative, full) in Files(string.Empty, int.MaxValue))
        {
            if (glob is not null && !glob.IsMatch(globOnName ? relative[(relative.LastIndexOf('/') + 1)..] : relative))
            {
                continue;
            }

            if (++scanned > RepoToolLimits.MaxSearchFiles || _time.GetElapsedTime(started) > RepoToolLimits.SearchTimeout)
            {
                truncated = true;
                break;
            }

            var info = new FileInfo(full);
            if (info.Length > RepoToolLimits.MaxSearchFileBytes)
            {
                continue;
            }

            var bytes = await File.ReadAllBytesAsync(full, cancellationToken);
            if (IsBinary(bytes))
            {
                continue;
            }

            // Searched after redaction: a pattern can't find (or probe) a secret.
            var lines = SecretScanner.Redact(Decode(bytes)).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                // The whole search shares one budget, checked on every line (not only between files).
                var remaining = RepoToolLimits.SearchTimeout - _time.GetElapsedTime(started);
                if (remaining <= TimeSpan.Zero)
                {
                    return TimedOut(matches);
                }

                if (backtracking && regex is not null && remaining < regex.MatchTimeout / 2)
                {
                    // A backtracking match may take at most what is left of the budget (rebuilt as the budget halves).
                    regex = new Regex(args.Query, SearchRegexOptions, remaining);
                }

                bool hit;
                try
                {
                    hit = regex?.IsMatch(lines[i]) ?? lines[i].Contains(args.Query, StringComparison.OrdinalIgnoreCase);
                }
                catch (RegexMatchTimeoutException)
                {
                    return TimedOut(matches);
                }

                if (!hit)
                {
                    continue;
                }

                if (matches.Count == RepoToolLimits.MaxSearchMatches)
                {
                    truncated = true;
                    break;
                }

                matches.Add(new SearchMatch(relative, i + 1, Shorten(lines[i].Trim(), RepoToolLimits.MaxMatchLineLength)));
            }

            if (truncated)
            {
                break;
            }

            if (_time.GetElapsedTime(started) > RepoToolLimits.SearchTimeout)
            {
                truncated = true;
                break;
            }
        }

        var header = $"{Counted(matches)} for '{Shorten(args.Query, 80)}'{(args.PathGlob is null ? string.Empty : $" in '{args.PathGlob}'")}{(truncated ? $" (truncated: at most {RepoToolLimits.MaxSearchMatches} matches, {RepoToolLimits.MaxSearchFiles} files, {RepoToolLimits.SearchTimeout.TotalSeconds:0} s)" : string.Empty)}\n";
        return Ok(header + Grouped(matches), truncated);
    }

    private sealed record SearchMatch(string Path, int Line, string Text);

    private static string Counted(List<SearchMatch> matches)
    {
        var files = matches.Select(m => m.Path).Distinct(StringComparer.Ordinal).Count();
        return $"{matches.Count} match{(matches.Count == 1 ? string.Empty : "es")}{(files == 0 ? string.Empty : $" in {files} file{(files == 1 ? string.Empty : "s")}")}";
    }

    /// <summary>FR-629: the matches under their file, each as <c>line: text</c> (files are searched one after another).</summary>
    private static string Grouped(List<SearchMatch> matches)
    {
        var text = new StringBuilder();
        string? path = null;
        foreach (var match in matches)
        {
            if (match.Path != path)
            {
                path = match.Path;
                text.Append(path).Append('\n');
            }

            text.Append("  ").Append(match.Line).Append(": ").Append(match.Text).Append('\n');
        }

        return text.ToString();
    }

    private const RegexOptions SearchRegexOptions = RegexOptions.CultureInvariant | RegexOptions.Multiline;

    /// <summary><c>SEARCH_TIMEOUT</c> with the matches found before the budget ran out.</summary>
    private static Outcome TimedOut(List<SearchMatch> matches)
    {
        var message = Error(
            RepoToolErrors.SearchTimeout,
            $"The search ran out of its {RepoToolLimits.SearchTimeout.TotalSeconds:0} s budget; simplify the regular expression, narrow pathGlob or use a plain-text query. {Counted(matches)} found before that:");
        return new Outcome(message + "\n" + Grouped(matches), RepoToolErrors.SearchTimeout, true);
    }
}
