namespace Tevrin.Packs.Careers;

/// <summary>FR-378: the prompt template names the definitions' agents use (one per agent, embedded as
/// <c>agents/&lt;key&gt;.md</c>, FR-623). FR-385, D-0.9.0-13: the one fact-checker prompt serves both <c>cv-fact-checker</c> and
/// <c>letter-fact-checker</c>, so it declares no <c>agent:</c> in its front matter.</summary>
public static class CareersPrompts
{
    public const string JobScout = "careers.job-scout";

    public const string FitScorer = "careers.fit-scorer";

    public const string CvTailor = "careers.cv-tailor";

    public const string FactChecker = "careers.fact-checker";

    public const string CoverLetterWriter = "careers.cover-letter-writer";

    public const string DigestWriter = "careers.digest-writer";

    public static IReadOnlyList<string> All { get; } = [JobScout, FitScorer, CvTailor, FactChecker, CoverLetterWriter, DigestWriter];

    /// <summary>FR-385: the context section that fills the fact-checker's <c>{{STAGE_ID}}</c> (the stage whose output it
    /// checks: <c>tailor</c> or <c>letter</c>). The engine doesn't put the stage id in a prompt, so the pack registers the
    /// name and the host's <c>IAgentContextProvider</c> supplies it.</summary>
    public const string StageIdContext = "stage_id";
}
