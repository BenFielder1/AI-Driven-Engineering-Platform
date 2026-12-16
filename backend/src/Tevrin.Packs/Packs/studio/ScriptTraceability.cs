using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-402, §4.90 S1–S6: the script traceability rules, pure. The hook counts as a <c>claim</c> line. The outro counts as a
/// <c>claim</c> line when it cites facts, and as a <c>cta</c> line when it cites none (the spec leaves its kind open).
/// <list type="bullet">
/// <item>S1: every claim line cites at least one fact id.</item>
/// <item>S2: every fact id exists in <c>research_notes</c>.</item>
/// <item>S3: every number in a claim line is among the numbers in its cited facts' claims.</item>
/// <item>S4: an opinion, transition or cta line has no number.</item>
/// <item>S5: words ÷ words per minute is within ±20% of the target (the brief's <c>targetMinutes</c>, else the channel's
/// <c>defaultMinutes</c>).</item>
/// <item>S6: no banned phrase appears (case-insensitive) in the hook, a heading, a line or the outro.</item>
/// </list>
/// S3 and S4 ignore window lengths (<see cref="StudioText.NumbersOutsideWindows"/>). Findings come line by line in script
/// order, then S5.
/// </summary>
public static class ScriptTraceabilityRules
{
    /// <summary>§4.90 S5: the runtime tolerance either side of the target.</summary>
    public const decimal Tolerance = 0.2m;

    public static IReadOnlyList<string> Check(Script script, ResearchNotes notes, ChannelProfile channel, ContentBrief brief)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(brief);
        var findings = new List<string>();
        var lines = new List<(string Path, ScriptLine Line)> { ("hook", script.Hook) };
        for (var s = 0; s < script.Sections.Count; s++)
        {
            var section = script.Sections[s];
            if (StudioText.BannedPhraseIn(section.Heading, channel.BannedPhrases) is { } bannedHeading)
            {
                findings.Add($"S6: sections[{Count(s)}].heading uses the banned phrase \"{bannedHeading}\"");
            }

            for (var l = 0; l < section.Lines.Count; l++)
            {
                lines.Add(($"sections[{Count(s)}].lines[{Count(l)}]", section.Lines[l]));
            }
        }

        lines.Add(("outro", script.Outro.FactIds.Count > 0 ? script.Outro with { Kind = ScriptLine.Claim } : script.Outro with { Kind = "cta" }));
        foreach (var (path, line) in lines)
        {
            CheckLine(path, line, notes, channel, findings);
        }

        var runtime = Runtime(script, channel);
        var target = brief.TargetMinutes ?? channel.DefaultMinutes;
        var (low, high) = (target * (1 - Tolerance), target * (1 + Tolerance));
        if (runtime < low || runtime > high)
        {
            findings.Add($"S5: runtime {Minutes(runtime)} min is outside {Minutes(low)}–{Minutes(high)}");
        }

        return findings;
    }

    /// <summary>§4.90 S5: the spoken words (hook, lines, outro), whitespace-split.</summary>
    public static int Words(Script script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return script.SpokenTexts().Sum(StudioText.Words);
    }

    /// <summary>§4.90 S5: the runtime in minutes (words ÷ words per minute).</summary>
    public static decimal Runtime(Script script, ChannelProfile channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        return Words(script) / channel.WordsPerMinute;
    }

    private static void CheckLine(string path, ScriptLine line, ResearchNotes notes, ChannelProfile channel, List<string> findings)
    {
        if (line.IsClaim && line.FactIds.Count == 0)
        {
            findings.Add($"S1: {path} is a claim with no fact ids");
        }

        var cited = new List<ResearchFact>();
        foreach (var id in line.FactIds.Distinct(StringComparer.Ordinal))
        {
            if (notes.Find(id) is { } fact)
            {
                cited.Add(fact);
            }
            else
            {
                findings.Add($"S2: {path} cites \"{id}\", which isn't in the research notes");
            }
        }

        var numbers = StudioText.NumbersOutsideWindows(line.Text);
        if (line.IsClaim)
        {
            if (line.FactIds.Count > 0)
            {
                var allowed = StudioText.Values(cited.Select(f => f.Claim));
                var ids = string.Join(", ", line.FactIds.Distinct(StringComparer.Ordinal));
                foreach (var number in StudioText.Unsupported(numbers, allowed))
                {
                    findings.Add($"S3: {path} states \"{number.Raw}\", which isn't in its facts ({ids})");
                }
            }
        }
        else if (numbers.Count > 0)
        {
            findings.Add($"S4: {path} ({line.Kind}) states \"{numbers[0].Raw}\"; a figure must be a cited claim");
        }

        if (StudioText.BannedPhraseIn(line.Text, channel.BannedPhrases) is { } banned)
        {
            findings.Add($"S6: {path} uses the banned phrase \"{banned}\"");
        }
    }

    private static string Minutes(decimal minutes) => minutes.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>FR-402: <c>studio.script-traceability</c>, the engine adapter of <see cref="ScriptTraceabilityRules"/>: it
/// validates the script writer's <c>script</c> (the stage output) against the run's <c>research_notes</c>, pinned
/// <c>channel_profile</c> and <c>content_brief</c>. It runs before the fact-checker (FR-377).</summary>
public sealed class ScriptTraceabilityGuard(IStudioInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("studio.script-traceability: there is no script to check.");
        }

        var notes = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ResearchNotes, cancellationToken).ConfigureAwait(false);
        var brief = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ContentBrief, cancellationToken).ConfigureAwait(false);
        if (notes is null || brief is null)
        {
            return GuardResult.Fail($"studio.script-traceability: the run has no {(notes is null ? StudioArtifacts.ResearchNotes : StudioArtifacts.ContentBrief)}.");
        }

        var channel = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ChannelProfile, cancellationToken).ConfigureAwait(false);
        try
        {
            var findings = ScriptTraceabilityRules.Check(
                Script.Read(output.Content), ResearchNotes.Read(notes), channel is null ? ChannelProfile.Default : ChannelProfile.Read(channel), ContentBrief.Read(brief));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("studio.script-traceability: " + e.Message);
        }
    }
}
