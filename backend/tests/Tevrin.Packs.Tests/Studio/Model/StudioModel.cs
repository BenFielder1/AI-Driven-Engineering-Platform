using System.Text.Json;
using static Tevrin.Packs.Studio.StudioJson;

namespace Tevrin.Packs.Studio;

/// <summary>§5.2 <c>channel_profile</c>: what the rules read (words per minute, the default length, banned phrases).</summary>
public sealed record ChannelProfile(string ChannelName, decimal WordsPerMinute, decimal DefaultMinutes, IReadOnlyList<string> BannedPhrases)
{
    public const decimal DefaultWordsPerMinute = 150;

    public const decimal DefaultLength = 8;

    /// <summary>The defaults, for a run with no channel profile (the engine refuses to start one, FR-352).</summary>
    public static ChannelProfile Default { get; } = new(string.Empty, DefaultWordsPerMinute, DefaultLength, []);

    public static ChannelProfile Read(string? json)
    {
        using var document = Parse(json, StudioArtifacts.ChannelProfile);
        var root = document.RootElement;
        return new ChannelProfile(
            Str(root, "channelName") ?? string.Empty,
            Num(root, "wordsPerMinute") is { } wpm && wpm > 0 ? wpm : DefaultWordsPerMinute,
            Num(root, "defaultMinutes") is { } minutes && minutes > 0 ? minutes : DefaultLength,
            Strings(root, "bannedPhrases"));
    }
}

/// <summary>§5.2: one pasted source of a content brief.</summary>
public sealed record BriefSource(string Id, string Title, string? Url, string? PublishedAt, string Text);

/// <summary>§5.2 <c>content_brief</c>: the pasted sources, the target length and the repeat override.</summary>
public sealed record ContentBrief(IReadOnlyList<BriefSource> Sources, decimal? TargetMinutes, bool AllowRepeat)
{
    public static ContentBrief Read(string? json)
    {
        using var document = Parse(json, StudioArtifacts.ContentBrief);
        var root = document.RootElement;
        return new ContentBrief(
            [.. Arr(root, "sources").Select(s => new BriefSource(
                Str(s, "id") ?? string.Empty, Str(s, "title") ?? string.Empty, Str(s, "url"), Str(s, "publishedAt"), Str(s, "text") ?? string.Empty))],
            Num(root, "targetMinutes") is { } target && target > 0 ? target : null,
            Bool(root, "allowRepeat"));
    }

    public BriefSource? Find(string? id) => Sources.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
}

/// <summary>§5.2 <c>topic</c>: the working title (the repeat veto's key).</summary>
public sealed record Topic(string WorkingTitle)
{
    public static Topic Read(string? json)
    {
        using var document = Parse(json, StudioArtifacts.Topic);
        return new Topic(Str(document.RootElement, "workingTitle") ?? string.Empty);
    }
}

/// <summary>§4.89: one research fact: a claim grounded in a verbatim quote of a source.</summary>
public sealed record ResearchFact(string Id, string Claim, string SourceId, string Quote);

/// <summary>§5.2 <c>research_notes</c>: the facts.</summary>
public sealed record ResearchNotes(IReadOnlyList<ResearchFact> Facts)
{
    public static ResearchNotes Read(string? json)
    {
        using var document = Parse(json, StudioArtifacts.ResearchNotes);
        return new ResearchNotes([.. Arr(document.RootElement, "facts").Select(f => new ResearchFact(
            Str(f, "id") ?? string.Empty, Str(f, "claim") ?? string.Empty, Str(f, "sourceId") ?? string.Empty, Str(f, "quote") ?? string.Empty))]);
    }

    public ResearchFact? Find(string id) => Facts.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));
}

/// <summary>§4.90: a spoken line: its kind (<c>claim</c>, <c>opinion</c>, <c>transition</c> or <c>cta</c>), text and
/// cited fact ids.</summary>
public sealed record ScriptLine(string Kind, string Text, IReadOnlyList<string> FactIds)
{
    public const string Claim = "claim";

    public bool IsClaim => string.Equals(Kind, Claim, StringComparison.Ordinal);
}

/// <summary>§4.90: a script section.</summary>
public sealed record ScriptSection(string Id, string Heading, string? Broll, IReadOnlyList<ScriptLine> Lines);

/// <summary>§4.90 <c>script</c>: the hook (a claim line), the sections and the outro.</summary>
public sealed record Script(ScriptLine Hook, IReadOnlyList<ScriptSection> Sections, ScriptLine Outro)
{
    public static Script Read(string? json)
    {
        using var document = Parse(json, StudioArtifacts.Script);
        var root = document.RootElement;
        return new Script(
            Part(Obj(root, "hook"), ScriptLine.Claim),
            [.. Arr(root, "sections").Select(s => new ScriptSection(
                Str(s, "id") ?? string.Empty,
                Str(s, "heading") ?? string.Empty,
                Str(s, "broll"),
                [.. Arr(s, "lines").Select(l => new ScriptLine(Str(l, "kind") ?? string.Empty, Str(l, "text") ?? string.Empty, Strings(l, "factIds")))]))],
            Part(Obj(root, "outro"), "outro"));
    }

    /// <summary>Every spoken text in order: the hook, each section's lines, the outro.</summary>
    public IEnumerable<string> SpokenTexts() =>
        Sections.SelectMany(s => s.Lines.Select(l => l.Text)).Prepend(Hook.Text).Append(Outro.Text);

    /// <summary>Every fact id the script cites, each once, in id order.</summary>
    public IReadOnlyList<string> CitedFactIds() =>
        [.. Sections.SelectMany(s => s.Lines).Prepend(Hook).Append(Outro)
            .SelectMany(l => l.FactIds)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(StudioTestText.FactOrder)
            .ThenBy(id => id, StringComparer.Ordinal)];

    private static ScriptLine Part(JsonElement part, string kind) =>
        new(kind, Str(part, "text") ?? string.Empty, Strings(part, "factIds"));
}

/// <summary>§4.91 <c>package</c>: the title, the thumbnail text and brief, the description and the facts it rests on.</summary>
public sealed record Package(string Title, string ThumbnailText, string ThumbnailBrief, string Description, IReadOnlyList<string> FactIds)
{
    public static Package Read(string? json)
    {
        using var document = Parse(json, StudioArtifacts.Package);
        var root = document.RootElement;
        return new Package(
            Str(root, "title") ?? string.Empty,
            Str(root, "thumbnailText") ?? string.Empty,
            Str(root, "thumbnailBrief") ?? string.Empty,
            Str(root, "description") ?? string.Empty,
            Strings(root, "factIds"));
    }
}

/// <summary>Test helpers for the studio's text rules, as the rules apply them.</summary>
public static class StudioTestText
{
    /// <summary>A fact id's number (<c>f12</c> → 12); other ids sort last.</summary>
    public static int FactOrder(string id) =>
        id is { Length: > 1 } && id[0] == 'f' && int.TryParse(id.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;
}
