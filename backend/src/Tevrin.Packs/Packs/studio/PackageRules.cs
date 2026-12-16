using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-404, §4.91 P1–P3: the package rules, pure, applied to each variant.
/// <list type="bullet">
/// <item>P1: <c>title</c> is 20–70 characters; <c>thumbnailText</c> is 1–5 words; <c>thumbnailBrief</c> is at most 500
/// characters; <c>description</c> at most 1,000.</item>
/// <item>P2: every number in the title, thumbnail text and description is among the numbers of the claims of the facts in
/// <c>factIds</c> (S3's window exception applies), and each of those ids is a research fact.</item>
/// <item>P3: no banned phrase (S6) in the title, thumbnail text, thumbnail brief or description.</item>
/// </list>
/// Lengths count the trimmed text's characters.
/// </summary>
public static class PackageRules
{
    public const int MinTitle = 20;

    public const int MaxTitle = 70;

    public const int MaxThumbnailWords = 5;

    public const int MaxThumbnailBrief = 500;

    public const int MaxDescription = 1000;

    public static IReadOnlyList<string> Check(Package package, ResearchNotes notes, ChannelProfile channel)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(channel);
        var findings = new List<string>();

        var title = package.Title.Trim().Length;
        if (title is < MinTitle or > MaxTitle)
        {
            findings.Add($"P1: title is {Count(title)} characters; write {MinTitle}–{MaxTitle}");
        }

        var words = StudioText.Words(package.ThumbnailText);
        if (words is 0 or > MaxThumbnailWords)
        {
            findings.Add($"P1: thumbnailText is {Count(words)} words; write 1–{MaxThumbnailWords}");
        }

        if (package.ThumbnailBrief.Trim().Length > MaxThumbnailBrief)
        {
            findings.Add($"P1: thumbnailBrief is {Count(package.ThumbnailBrief.Trim().Length)} characters; write at most {MaxThumbnailBrief}");
        }

        if (package.Description.Trim().Length > MaxDescription)
        {
            findings.Add($"P1: description is {Count(package.Description.Trim().Length)} characters; write at most 1,000");
        }

        var cited = new List<ResearchFact>();
        foreach (var id in package.FactIds.Distinct(StringComparer.Ordinal))
        {
            if (notes.Find(id) is { } fact)
            {
                cited.Add(fact);
            }
            else
            {
                findings.Add($"P2: factIds cites \"{id}\", which isn't in the research notes");
            }
        }

        var allowed = StudioText.Values(cited.Select(f => f.Claim));
        var ids = package.FactIds.Count == 0 ? "none cited" : string.Join(", ", package.FactIds.Distinct(StringComparer.Ordinal));
        foreach (var (field, text) in new[] { ("title", package.Title), ("thumbnailText", package.ThumbnailText), ("description", package.Description) })
        {
            foreach (var number in StudioText.Unsupported(StudioText.NumbersOutsideWindows(text), allowed))
            {
                findings.Add($"P2: {field} states \"{number.Raw}\", which isn't in its facts ({ids})");
            }
        }

        foreach (var (field, text) in new[]
        {
            ("title", package.Title), ("thumbnailText", package.ThumbnailText), ("thumbnailBrief", package.ThumbnailBrief), ("description", package.Description),
        })
        {
            if (StudioText.BannedPhraseIn(text, channel.BannedPhrases) is { } banned)
            {
                findings.Add($"P3: {field} uses the banned phrase \"{banned}\"");
            }
        }

        return findings;
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>FR-404: <c>studio.package-rules</c>, the engine adapter of <see cref="PackageRules"/>: it validates each
/// packager variant (the stage output of that variant's attempt) against the run's <c>research_notes</c> and pinned
/// <c>channel_profile</c>.</summary>
public sealed class PackageRulesGuard(IStudioInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("studio.package-rules: there is no package to check.");
        }

        var notes = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ResearchNotes, cancellationToken).ConfigureAwait(false);
        if (notes is null)
        {
            return GuardResult.Fail("studio.package-rules: the run has no research_notes.");
        }

        var channel = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ChannelProfile, cancellationToken).ConfigureAwait(false);
        try
        {
            var findings = PackageRules.Check(
                Package.Read(output.Content), ResearchNotes.Read(notes), channel is null ? ChannelProfile.Default : ChannelProfile.Read(channel));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("studio.package-rules: " + e.Message);
        }
    }
}
