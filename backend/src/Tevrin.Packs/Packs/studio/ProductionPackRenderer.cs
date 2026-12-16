using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tevrin.Packs.Studio;

/// <summary>What <see cref="ProductionPackRenderer"/> renders: the chosen package, the script, the research notes, the
/// brief's sources, the channel profile (words per minute) and the fact-checker's warnings.</summary>
public sealed record ProductionInputs(
    Package Package,
    Script Script,
    ResearchNotes Notes,
    ContentBrief Brief,
    ChannelProfile Channel,
    IReadOnlyList<ScriptWarning> Warnings);

/// <summary>
/// FR-405, §4.92: the production pack (Markdown), pure and deterministic: the same inputs give the same bytes. The layout,
/// blocks separated by one blank line:
/// <code>
/// # &lt;title&gt;
/// &gt; Runtime ~&lt;m:ss&gt; at &lt;wpm&gt; wpm · Review before publishing: Tevrin publishes nothing.
/// &gt; Fact-checker warnings: &lt;n, or "none"&gt;
/// &gt; - &lt;path&gt;: &lt;reason&gt; ("&lt;claim&gt;")     (one line per warning)
/// ## Thumbnail
/// **&lt;thumbnailText&gt;**: &lt;thumbnailBrief&gt;
/// ## Description              (the heading always; an empty description has no body)
/// ## Script
/// ### 0:00 Hook, then ### &lt;m:ss&gt; &lt;heading&gt; per section (each line, claims with [fact ids], then _B-roll: …_),
/// then ### &lt;m:ss&gt; Outro
/// ## Sources
/// - f1: "&lt;quote&gt;" (&lt;source title&gt;, &lt;url or "no URL"&gt;, &lt;publishedAt or "undated"&gt;)
/// </code>
/// Every heading is always present: §4.92 gives no placeholder, so an empty body (a blank description, no cited facts) is
/// left out. Blocks are separated by one blank line so the Markdown renders the layout's lines, as careers' §4.82 pack
/// does. A section's time is the spoken words before it ÷ words per minute, rounded down to whole seconds; the runtime is all
/// the words, rounded the same way. Only the facts the script cites are listed, in id order. Each line of the script is
/// its own paragraph. Text is trimmed and a line's inner line breaks become spaces (the description keeps its lines).
/// Line endings are <c>\n</c>, there is no trailing whitespace, and the pack ends with one <c>\n</c>.
/// </summary>
public static partial class ProductionPackRenderer
{
    public const string Separator = " · ";

    [GeneratedRegex(@"\s*\r?\n\s*", RegexOptions.CultureInvariant)]
    private static partial Regex LineBreaks();

    public static string Render(ProductionInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var (package, script, channel) = (inputs.Package, inputs.Script, inputs.Channel);
        var wpm = channel.WordsPerMinute;
        var blocks = new List<string> { $"# {One(package.Title)}" };

        var review = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"> Runtime ~{Clock(ScriptTraceabilityRules.Words(script), wpm)} at {wpm.ToString("0.##", CultureInfo.InvariantCulture)} wpm")
            .Append(CultureInfo.InvariantCulture, $"{Separator}Review before publishing: Tevrin publishes nothing.\n")
            .Append(CultureInfo.InvariantCulture, $"> Fact-checker warnings: {(inputs.Warnings.Count == 0 ? "none" : inputs.Warnings.Count.ToString(CultureInfo.InvariantCulture))}");
        foreach (var warning in inputs.Warnings)
        {
            var path = One(warning.Path);
            var claim = One(warning.Claim);
            review.Append(CultureInfo.InvariantCulture, $"\n> - {(path.Length == 0 ? "script" : path)}: {One(warning.Reason)}{(claim.Length == 0 ? string.Empty : $" (\"{claim}\")")}");
        }

        blocks.Add(review.ToString());

        blocks.Add("## Thumbnail");
        blocks.Add($"**{One(package.ThumbnailText)}**: {One(package.ThumbnailBrief)}".TrimEnd());

        // §4.92 shows every section heading, with no placeholder for an empty body.
        blocks.Add("## Description");
        blocks.Add(Multiline(package.Description));

        blocks.Add("## Script");
        blocks.Add("### 0:00 Hook");
        blocks.Add(Line(script.Hook, cites: true));
        var wordsBefore = StudioText.Words(script.Hook.Text);
        foreach (var section in script.Sections)
        {
            blocks.Add($"### {Clock(wordsBefore, wpm)} {One(section.Heading)}");
            blocks.AddRange(section.Lines.Select(l => Line(l, l.IsClaim)).Where(l => l.Length > 0));
            if (One(section.Broll) is { Length: > 0 } broll)
            {
                blocks.Add($"_B-roll: {broll}_");
            }

            wordsBefore += section.Lines.Sum(l => StudioText.Words(l.Text));
        }

        blocks.Add($"### {Clock(wordsBefore, wpm)} Outro");
        if (Line(script.Outro, cites: true) is { Length: > 0 } outro)
        {
            blocks.Add(outro);
        }

        blocks.Add("## Sources");
        blocks.Add(string.Join('\n', script.CitedFactIds().Select(id => Source(id, inputs.Notes, inputs.Brief))));

        return string.Join("\n\n", blocks.Where(b => b.Length > 0)) + "\n";
    }

    /// <summary>§4.92: <paramref name="words"/> ÷ <paramref name="wpm"/> as <c>m:ss</c>, rounded down to whole seconds.</summary>
    public static string Clock(int words, decimal wpm)
    {
        var seconds = wpm <= 0 ? 0 : (long)decimal.Floor(words * 60m / wpm);
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }

    private static string Line(ScriptLine line, bool cites)
    {
        var text = One(line.Text);
        var ids = line.FactIds.Select(One).Where(id => id.Length > 0).ToList();
        return cites && ids.Count > 0 ? $"{text} [{string.Join(", ", ids)}]".Trim() : text;
    }

    private static string Source(string id, ResearchNotes notes, ContentBrief brief)
    {
        var fact = notes.Find(id);
        var source = brief.Find(fact?.SourceId);
        var title = One(source?.Title) is { Length: > 0 } t ? t : One(fact?.SourceId) is { Length: > 0 } sid ? sid : "unknown source";
        var url = One(source?.Url) is { Length: > 0 } u ? u : "no URL";
        var published = One(source?.PublishedAt) is { Length: > 0 } p ? p : "undated";
        return $"- {id}: \"{One(fact?.Quote)}\" ({title}, {url}, {published})";
    }

    /// <summary>Trimmed, with inner line breaks as single spaces.</summary>
    private static string One(string? text) => string.IsNullOrWhiteSpace(text) ? string.Empty : LineBreaks().Replace(text.Trim(), " ");

    /// <summary>Trimmed, with <c>\n</c> line endings and no trailing whitespace on any line.</summary>
    private static string Multiline(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? string.Empty
            : string.Join('\n', text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd())).Trim();
}
