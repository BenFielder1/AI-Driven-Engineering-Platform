namespace Tevrin.Packs.Careers;

/// <summary>FR-385: the job types of the pack's <c>agents:</c> bindings (a binding needs a registered job type,
/// D-0.7.0-42).</summary>
public static class CareersJobTypes
{
    /// <summary>The <c>cv-fact-checker</c> binding on <c>tailor</c> (binding job types are unique per pipeline).</summary>
    public const string CvFactCheck = "careers.cv-fact-check";

    /// <summary>The <c>letter-fact-checker</c> binding on <c>letter</c>.</summary>
    public const string LetterFactCheck = "careers.letter-fact-check";

    public static IReadOnlyList<string> All { get; } = [CvFactCheck, LetterFactCheck];
}
