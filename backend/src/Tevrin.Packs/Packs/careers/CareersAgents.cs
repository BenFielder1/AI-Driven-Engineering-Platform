namespace Tevrin.Packs.Careers;

/// <summary>FR-380, FR-390: the agent keys of <c>job-application</c> and <c>job-digest</c>.</summary>
public static class CareersAgents
{
    public const string JobScout = "job-scout";

    public const string FitScorer = "fit-scorer";

    public const string CvTailor = "cv-tailor";

    /// <summary>FR-385, D-0.9.0-13: the fact-checker validator agent bound on <c>tailor</c> (prompt
    /// <c>careers.fact-checker</c>). Agent keys are unique per pipeline, so the CV's and the letter's checkers are two keys
    /// sharing one prompt.</summary>
    public const string CvFactChecker = "cv-fact-checker";

    /// <summary>FR-385, D-0.9.0-13: the fact-checker validator agent bound on <c>letter</c> (the same prompt).</summary>
    public const string LetterFactChecker = "letter-fact-checker";

    public const string CoverLetterWriter = "cover-letter-writer";

    public const string DigestWriter = "digest-writer";

    public static IReadOnlyList<string> All { get; } = [JobScout, FitScorer, CvTailor, CvFactChecker, CoverLetterWriter, LetterFactChecker, DigestWriter];
}
