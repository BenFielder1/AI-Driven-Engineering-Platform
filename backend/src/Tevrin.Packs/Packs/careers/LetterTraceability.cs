using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>§4.81: <c>cover_letter.paragraphs[i]</c>.</summary>
public sealed record LetterParagraph(string Text, IReadOnlyList<string> Sources);

/// <summary>§4.81: the cover letter writer's <c>cover_letter</c>.</summary>
public sealed record CoverLetter(string Greeting, IReadOnlyList<LetterParagraph> Paragraphs, string SignOff)
{
    public static CoverLetter Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.CoverLetter);
        var root = document.RootElement;
        return new CoverLetter(
            CareersJson.Str(root, "greeting") ?? string.Empty,
            [.. CareersJson.Arr(root, "paragraphs").Select(p => new LetterParagraph(CareersJson.Str(p, "text") ?? string.Empty, CareersJson.Strings(p, "sources")))],
            CareersJson.Str(root, "signOff") ?? string.Empty);
    }
}

/// <summary>
/// FR-386, §4.81: the cover letter rules L1–L4, pure; one finding per broken instance, in rule order and then paragraph
/// order. A source is a master CV id or <c>job:&lt;requirementId&gt;</c>.
/// <list type="bullet">
/// <item>L1: as T5, every number in a paragraph that cites master CV sources is among those sources' numbers. A paragraph
/// citing none may make no claim about the candidate, which the fact-checker enforces (FR-385).</item>
/// <item>L2: every source exists: a master CV id, or a requirement id of the run's <c>job</c>.</item>
/// <item>L3 (D-0.9.0-14): the letter names <c>job.company</c> at least once (case-insensitive, whole words), and names no
/// other master CV role employer as the company being applied to: an exact, case-insensitive match of the employer
/// directly after one of <see cref="ApplyingPhrases"/> ("join", "joining", "apply to", "applying to", "role at", "position
/// at", "opportunity at", "team at"). So "At Acme Ltd I led…" passes, and "I'm excited to join Acme Ltd" fails when Acme
/// Ltd is a past employer and not <c>job.company</c>. One finding per sentence and employer.</item>
/// <item>L4: 150–450 words in total (whitespace-split, over the greeting, paragraphs and sign-off).</item>
/// </list>
/// </summary>
public static partial class LetterTraceabilityRules
{
    public const string JobSourcePrefix = "job:";

    public const int MinWords = 150;

    public const int MaxWords = 450;

    [GeneratedRegex(@"(?<=[.!?])\s+|\n+", RegexOptions.CultureInvariant)]
    private static partial Regex SentenceBreak();

    /// <summary>§4.81 L3 (D-0.9.0-14): the phrases an employer name must directly follow to be named as the company being
    /// applied to.</summary>
    public static IReadOnlyList<string> ApplyingPhrases { get; } =
        ["join", "joining", "apply to", "applying to", "role at", "position at", "opportunity at", "team at"];

    /// <summary>Any of <see cref="ApplyingPhrases"/> as whole words (any whitespace between words), then whitespace.</summary>
    private static readonly string ApplyingPattern =
        @"(?<![\p{L}\p{N}])(?:" + string.Join('|', ApplyingPhrases.Select(p => string.Join(@"\s+", p.Split(' ').Select(Regex.Escape)))) + @")\s+";

    public static IReadOnlyList<string> Check(CoverLetter letter, Job job, MasterCv master)
    {
        ArgumentNullException.ThrowIfNull(letter);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(master);
        var l1 = new List<string>();
        var l2 = new List<string>();
        var l3 = new List<string>();
        var requirementIds = job.Requirements.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        for (var i = 0; i < letter.Paragraphs.Count; i++)
        {
            var paragraph = letter.Paragraphs[i];
            var path = $"paragraphs[{i}]";
            foreach (var source in paragraph.Sources)
            {
                if (source.StartsWith(JobSourcePrefix, StringComparison.Ordinal))
                {
                    if (!requirementIds.Contains(source[JobSourcePrefix.Length..]))
                    {
                        l2.Add($"L2: {path} cites \"{source}\", which isn't a requirement of the job");
                    }
                }
                else if (master.Item(source) is null)
                {
                    l2.Add($"L2: {path} cites \"{source}\", which isn't in the master CV");
                }
            }

            var cited = paragraph.Sources.Select(master.Item).OfType<MasterItem>().DistinctBy(item => item.Id).ToList();
            if (cited.Count > 0)
            {
                var allowed = TextNumbers.Values(cited.SelectMany(item => item.NumberTexts));
                l1.AddRange(TextNumbers.Unsupported(paragraph.Text, allowed).Select(n =>
                    $"L1: {path} states \"{n.Raw}\", which isn't in its sources ({CvTraceabilityRules.Quotes(cited)})"));
            }
        }

        var all = string.Join("\n", [letter.Greeting, .. letter.Paragraphs.Select(p => p.Text), letter.SignOff]);
        if (job.Company.Trim().Length > 0 && !Names(all, job.Company.Trim()))
        {
            l3.Add($"L3: the letter never names {job.Company.Trim()}");
        }

        var others = master.Roles.Select(r => r.Employer.Trim())
            .Where(e => e.Length > 0 && !string.Equals(e, job.Company.Trim(), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var parts = new List<(string Path, string Text)> { ("greeting", letter.Greeting) };
        parts.AddRange(letter.Paragraphs.Select((p, i) => ($"paragraphs[{i}]", p.Text)));
        parts.Add(("signOff", letter.SignOff));
        foreach (var (path, text) in parts)
        {
            foreach (var sentence in SentenceBreak().Split(text).Select(s => s.Trim()).Where(s => s.Length > 0))
            {
                l3.AddRange(others.Where(e => AppliesTo(sentence, e))
                    .Select(e => $"L3: {path} names {e} as the company being applied to (\"{sentence}\")"));
            }
        }

        var words = all.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var l4 = words is < MinWords or > MaxWords
            ? new List<string> { $"L4: the letter has {words} words ({MinWords}–{MaxWords})" }
            : [];

        return [.. l1, .. l2, .. l3, .. l4];
    }

    /// <summary>Whether <paramref name="text"/> names <paramref name="employer"/> directly after one of the applying phrases
    /// (whole words, case-insensitive).</summary>
    private static bool AppliesTo(string text, string employer) =>
        Regex.IsMatch(
            text,
            ApplyingPattern + Regex.Escape(employer) + @"(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

    /// <summary>Whether <paramref name="text"/> contains <paramref name="name"/> as whole words, case-insensitively.</summary>
    private static bool Names(string text, string name) =>
        Regex.IsMatch(text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}

/// <summary>FR-386: <c>careers.letter-traceability</c>, the engine adapter of <see cref="LetterTraceabilityRules"/>: it
/// validates the <c>cover_letter</c> (the stage output) against the run's <c>job</c> and pinned <c>master_cv</c>, before the
/// fact-checker (FR-377).</summary>
public sealed class LetterTraceabilityGuard(ICareersInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("careers.letter-traceability: there is no cover_letter to check.");
        }

        var job = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Job, cancellationToken).ConfigureAwait(false);
        var masterCv = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.MasterCv, cancellationToken).ConfigureAwait(false);
        if (job is null || masterCv is null)
        {
            return GuardResult.Fail($"careers.letter-traceability: the run has no {(job is null ? CareersArtifacts.Job : CareersArtifacts.MasterCv)}.");
        }

        try
        {
            var findings = LetterTraceabilityRules.Check(CoverLetter.Read(output.Content), Job.Read(job), MasterCv.Read(masterCv));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("careers.letter-traceability: " + e.Message);
        }
    }
}
