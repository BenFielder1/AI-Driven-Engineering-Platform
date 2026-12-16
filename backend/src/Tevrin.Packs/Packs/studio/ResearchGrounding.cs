using System.Globalization;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-401, §4.89 R1–R4: the research grounding rules, pure. Each research fact quotes a pasted source verbatim (after
/// <see cref="StudioText.Normalise"/>), and its claim states no number its quote doesn't.
/// <list type="bullet">
/// <item>R1: ids are <c>f1</c>, <c>f2</c>, … and unique; there are 3–60 facts.</item>
/// <item>R2: <c>sourceId</c> is a brief source's id, and the normalised quote (10–500 characters) is in that source's
/// normalised text.</item>
/// <item>R3: every number in the claim is among the numbers in its quote (§4.80's rule; no window exception).</item>
/// <item>R4: every claim is 1–400 characters.</item>
/// </list>
/// Findings come in order: the count, then each fact's in fact order.
/// </summary>
public static partial class ResearchGroundingRules
{
    public const int MinFacts = 3;

    public const int MaxFacts = 60;

    public const int MinQuote = 10;

    public const int MaxQuote = 500;

    public const int MaxClaim = 400;

    [GeneratedRegex("^f[1-9][0-9]{0,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex FactId();

    public static IReadOnlyList<string> Check(ResearchNotes notes, ContentBrief brief)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(brief);
        var findings = new List<string>();
        if (notes.Facts.Count is < MinFacts or > MaxFacts)
        {
            findings.Add($"R1: there are {Count(notes.Facts.Count)} facts; give {MinFacts}–{MaxFacts}");
        }

        foreach (var group in notes.Facts.GroupBy(f => f.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            findings.Add($"R1: id \"{group.Key}\" is used {Count(group.Count())} times");
        }

        var sources = brief.Sources.ToDictionary(s => s.Id, s => StudioText.Normalise(s.Text), StringComparer.Ordinal);
        for (var i = 0; i < notes.Facts.Count; i++)
        {
            var fact = notes.Facts[i];
            var name = FactId().IsMatch(fact.Id) ? fact.Id : $"facts[{Count(i)}]";
            if (!FactId().IsMatch(fact.Id))
            {
                findings.Add($"R1: {name}'s id \"{fact.Id}\" isn't of the form f1, f2, …");
            }

            var quote = StudioText.Normalise(fact.Quote);
            if (!sources.TryGetValue(fact.SourceId, out var source))
            {
                findings.Add($"R2: {name} cites source \"{fact.SourceId}\", which isn't in the content brief");
            }
            else if (quote.Length is < MinQuote or > MaxQuote)
            {
                findings.Add($"R2: {name}'s quote is {Count(quote.Length)} characters; quote {MinQuote}–{MaxQuote}");
            }
            else if (!source.Contains(quote, StringComparison.Ordinal))
            {
                findings.Add($"R2: {name}'s quote isn't in source {fact.SourceId}");
            }

            var quoted = StudioText.Values([fact.Quote]);
            foreach (var number in StudioText.Unsupported(StudioText.Numbers(fact.Claim), quoted))
            {
                findings.Add($"R3: {name} states \"{number.Raw}\", which isn't in its quote");
            }

            var claim = fact.Claim.Trim();
            if (claim.Length is 0 or > MaxClaim)
            {
                findings.Add($"R4: {name}'s claim is {Count(claim.Length)} characters; write 1–{MaxClaim}");
            }
        }

        return findings;
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>FR-401: <c>studio.research-grounding</c>, the engine adapter of <see cref="ResearchGroundingRules"/>: it
/// validates the researcher's <c>research_notes</c> (the stage output) against the run's <c>content_brief</c>, failing with
/// one reason per finding (fed back to the next attempt).</summary>
public sealed class ResearchGroundingGuard(IStudioInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("studio.research-grounding: there are no research_notes to check.");
        }

        var brief = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ContentBrief, cancellationToken).ConfigureAwait(false);
        if (brief is null)
        {
            return GuardResult.Fail("studio.research-grounding: the run has no content_brief.");
        }

        try
        {
            var findings = ResearchGroundingRules.Check(ResearchNotes.Read(output.Content), ContentBrief.Read(brief));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("studio.research-grounding: " + e.Message);
        }
    }
}
