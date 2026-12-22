using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Specs;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Execution;

/// <summary>
/// A heading of the specification (FR-628). <see cref="Key"/> is its lookup key: the title in lower case with dashes and
/// without its number (<c>## 5. API Contracts</c> → <c>api-contracts</c>), so renumbering keeps it; a repeated title gets
/// <c>-2</c>, <c>-3</c>, … <see cref="Line"/> and <see cref="EndLine"/> are 0-based, the end exclusive.
/// </summary>
public sealed record SpecHeading(int Level, string Title, string Key, int Line, int EndLine);

/// <summary>A requirement of the specification (FR-628): its ID, short title, tags, whole text and Given/When/Then criteria.</summary>
public sealed record IndexedRequirement(
    string Id, string Title, IReadOnlyList<RequirementTag> Tags, string Text, IReadOnlyList<string> AcceptanceCriteria, int Line);

/// <summary>
/// FR-628, §4.135: the specification, addressable by heading and requirement ID. Never throws on an odd document: headings
/// inside code fences don't count, repeated headings and IDs are kept, and a missing "Functional Requirements" section means
/// the whole document is searched for requirements (<see cref="RequirementParser"/>).
/// </summary>
public sealed partial class SpecificationIndex
{
    /// <summary>The longest requirement title in the index; a one-line requirement would otherwise put its whole text there.</summary>
    public const int MaxTitleLength = 120;

    private readonly string[] _lines;
    private readonly Dictionary<string, IndexedRequirement> _byId;

    private SpecificationIndex(string markdown, string[] lines, IReadOnlyList<SpecHeading> headings, IReadOnlyList<IndexedRequirement> requirements)
    {
        Markdown = markdown;
        _lines = lines;
        Headings = headings;
        Requirements = requirements;
        _byId = requirements.ToDictionary(r => r.Id, StringComparer.Ordinal);
    }

    /// <summary>The whole specification, with <c>\n</c> line endings.</summary>
    public string Markdown { get; }

    /// <summary>Every heading, in document order.</summary>
    public IReadOnlyList<SpecHeading> Headings { get; }

    /// <summary>Every requirement once, in document order. An ID used twice has the text of each use.</summary>
    public IReadOnlyList<IndexedRequirement> Requirements { get; }

    public static SpecificationIndex Parse(string? markdown)
    {
        var text = ContentHash.NormaliseLineEndings(markdown ?? string.Empty).Trim();
        var lines = text.Split('\n');
        var headings = ReadHeadings(text, lines.Length);
        return new SpecificationIndex(text, lines, headings, ReadRequirements(text, lines, headings));
    }

    /// <summary>The requirement with this ID (<c>fr-03</c> finds <c>FR-3</c>), or <c>null</c>.</summary>
    public IndexedRequirement? FindRequirement(string? id) =>
        RequirementParser.NormaliseId(id) is { } normalised ? _byId.GetValueOrDefault(normalised) : null;

    /// <summary>
    /// The headings <paramref name="heading"/> names: every one with that title (ignoring case, emphasis, <c>#</c> marks and a
    /// leading number), else the one with that key. Empty when there is none.
    /// </summary>
    public IReadOnlyList<SpecHeading> FindHeadings(string? heading)
    {
        var name = (heading ?? string.Empty).Trim().TrimStart('#').Trim();
        if (name.Length == 0)
        {
            return [];
        }

        var byTitle = Headings.Where(h => SpecSections.SameTitle(h.Title, name)).ToList();
        return byTitle.Count > 0 ? byTitle : [.. Headings.Where(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>The whole section: its heading line and everything up to the next heading of the same or a higher level.</summary>
    public string SectionText(SpecHeading heading)
    {
        ArgumentNullException.ThrowIfNull(heading);
        return Slice(_lines, heading.Line, heading.EndLine);
    }

    /// <summary>
    /// §4.135 "Specification index": every heading, indented by level, and every requirement's ID, tags and title, in document
    /// order. A repeated title shows its lookup key.
    /// </summary>
    public string Render()
    {
        var repeated = Headings.GroupBy(h => SpecSections.Normalise(h.Title), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).SelectMany(g => g).ToHashSet();
        var requirementLines = Requirements.ToDictionary(r => r.Line);
        var entries = Headings.Where(h => !requirementLines.ContainsKey(h.Line))
            .Select(h => (h.Line, h.Level, Text: CodeGeneration.OneLine(h.Title) + (repeated.Contains(h) ? $" (key: {h.Key})" : string.Empty)))
            .Concat(Requirements.Select(r => (r.Line, Level: LevelAt(r.Line), Text: Label(r))))
            .OrderBy(e => e.Line)
            .ToList();
        var top = entries.Count == 0 ? 1 : entries.Min(e => e.Level);
        var sb = new StringBuilder();
        foreach (var (_, level, text) in entries)
        {
            sb.Append(' ', (level - top) * 2).Append("- ").Append(text).Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary><c>FR-3 [changed]: Export</c>.</summary>
    internal static string Label(IndexedRequirement requirement) =>
        requirement.Id
        + string.Concat(requirement.Tags.Select(t => $" [{t.ToWire()}]"))
        + (requirement.Title.Length == 0 ? string.Empty : ": " + requirement.Title);

    /// <summary>A requirement heading's own level; a list or paragraph requirement is one below the heading it is under.</summary>
    private int LevelAt(int line)
    {
        var above = Headings.LastOrDefault(h => h.Line <= line);
        return above is null ? 1 : above.Line == line ? above.Level : above.Level + 1;
    }

    private static List<SpecHeading> ReadHeadings(string text, int lineCount)
    {
        var raw = SpecSections.Headings(text).ToList();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<SpecHeading>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var next = raw.FindIndex(i + 1, h => h.Level <= raw[i].Level);
            var slug = NotKeyCharacters().Replace(SpecSections.Normalise(raw[i].Title).ToLowerInvariant(), "-").Trim('-');
            slug = slug.Length == 0 ? "section" : slug;
            var key = slug;
            for (var n = 2; !keys.Add(key); n++)
            {
                key = $"{slug}-{n.ToString(CultureInfo.InvariantCulture)}";
            }

            result.Add(new SpecHeading(raw[i].Level, raw[i].Title, key, raw[i].Line, next < 0 ? lineCount : raw[next].Line));
        }

        return result;
    }

    private static List<IndexedRequirement> ReadRequirements(string text, string[] lines, List<SpecHeading> headings)
    {
        var scan = RequirementParser.Parse(text);
        if (scan.SectionFound && scan.Requirements.Count == 0)
        {
            // "## FR-1" next to "## Functional Requirements" is outside that section: search the whole document instead.
            var titles = headings.Where(h => SpecSections.SameTitle(h.Title, RequirementParser.SectionTitle)).Select(h => h.Line).ToHashSet();
            scan = RequirementParser.Parse(string.Join('\n', lines.Select((line, i) => titles.Contains(i) ? string.Empty : line)));
        }

        var headingAt = headings.ToDictionary(h => h.Line);
        var starts = scan.Requirements.Select(r => r.Line - 1).ToList();
        var uses = scan.Requirements
            .Select(r => (Requirement: r, Start: r.Line - 1, End: EndOf(r.Line - 1, lines, headings, headingAt, starts)))
            .ToList();
        return
        [
            .. uses.GroupBy(u => u.Requirement.Id, StringComparer.Ordinal).Select(group =>
            {
                // A line of another requirement's text that starts with this ID is a mention, unless it is the only use.
                var own = group.Where(u => !uses.Any(o => o.Start < u.Start && u.Start < o.End)).ToList();
                own = own.Count == 0 ? [.. group] : own;
                var body = string.Join("\n\n", own.Select(u => Slice(lines, u.Start, u.End)));
                var first = own[0].Requirement;
                return new IndexedRequirement(first.Id, ShortTitle(first.Title), first.Tags, body, Criteria(body), own[0].Start);
            }).OrderBy(r => r.Line),
        ];
    }

    /// <summary>
    /// Where a requirement's text ends. A heading requirement runs to the next heading of the same or a higher level, or a
    /// deeper requirement heading. A list or paragraph requirement runs to the next requirement that isn't indented under it,
    /// or the next heading other than "Acceptance …". Text that might belong to it is kept: a covered requirement is never cut.
    /// </summary>
    private static int EndOf(int start, string[] lines, List<SpecHeading> headings, Dictionary<int, SpecHeading> headingAt, List<int> starts)
    {
        if (headingAt.TryGetValue(start, out var own))
        {
            var deeper = starts.Where(s => s > start && s < own.EndLine && headingAt.ContainsKey(s)).Select(s => (int?)s).Min();
            return deeper ?? own.EndLine;
        }

        var nextHeading = headings.FirstOrDefault(h => h.Line > start && !AcceptanceTitle().IsMatch(SpecSections.Normalise(h.Title)))?.Line ?? lines.Length;
        var nextRequirement = starts.Where(s => s > start && Indent(lines[s]) <= 1).Select(s => (int?)s).Min() ?? lines.Length;
        return Math.Min(nextHeading, nextRequirement);
    }

    private static int Indent(string line) => line.TakeWhile(c => c is ' ' or '\t').Sum(c => c == '\t' ? 4 : 1);

    private static string Slice(string[] lines, int start, int end) => string.Join('\n', lines[start..end]).Trim();

    /// <summary>The title without a criterion or a second sentence on the same line, at most <see cref="MaxTitleLength"/> characters.</summary>
    private static string ShortTitle(string title)
    {
        var text = title;
        if (CriterionStart(text) is var given and >= 0)
        {
            text = text[..given];
        }

        var sentence = text.IndexOf(". ", StringComparison.Ordinal);
        text = (sentence > 0 ? text[..sentence] : text).Trim(' ', ':', '-', '–', '—', '.', ',', '(');
        return StepPackText.Cap(text, MaxTitleLength);
    }

    /// <summary>Each "given … when … then …" of the text: it starts at "given" and runs to a blank line, a heading or the next one.</summary>
    private static List<string> Criteria(string text)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        void Close()
        {
            var block = current.ToString().Trim();
            if (CriterionStart(block) == 0)
            {
                result.Add(block);
            }

            current.Clear();
        }

        foreach (var line in text.Split('\n').Select(l => l.Trim()))
        {
            var complete = current.Length > 0 && CriterionStart(current.ToString()) == 0;
            if (line.StartsWith('#') || (line.Length == 0 && complete))
            {
                Close();
                continue;
            }

            if (Given().Match(line) is { Success: true } given && (current.Length == 0 || complete || LeadingGiven().IsMatch(line)))
            {
                Close();
                current.Append(line.AsSpan(given.Index)).Append('\n');
            }
            else if (current.Length > 0 && line.Length > 0)
            {
                current.Append(line).Append('\n');
            }
        }

        Close();
        return result;
    }

    /// <summary>Where a "given … when … then" starts in the text, or -1.</summary>
    private static int CriterionStart(string text) =>
        Given().Match(text) is { Success: true } given
        && When().Match(text, given.Index) is { Success: true } when
        && Then().IsMatch(text, when.Index)
            ? given.Index
            : -1;

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NotKeyCharacters();

    [GeneratedRegex(@"^acceptance\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AcceptanceTitle();

    [GeneratedRegex(@"\bgiven\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Given();

    [GeneratedRegex(@"^(?:[-*+]\s+|\d{1,3}[.)]\s+)?[\s*_`]*given\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LeadingGiven();

    [GeneratedRegex(@"\bwhen\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex When();

    [GeneratedRegex(@"\bthen\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Then();
}
