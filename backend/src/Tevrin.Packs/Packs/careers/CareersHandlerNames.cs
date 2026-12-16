namespace Tevrin.Packs.Careers;

/// <summary>FR-383, FR-387, FR-389, FR-390: the careers pack's stage handler names. None is external (FR-388: nothing leaves
/// Tevrin). FR-518 (1.0.0): <see cref="All"/> are the handlers that stay compiled; the others are 0.9.0 names, now aliases of
/// the computations that replaced them (<see cref="CareersRules.Aliases"/>), which no class implements.</summary>
public static class CareersHandlerNames
{
    /// <summary>FR-383, §4.79: 0.9.0's <c>fit_assessment</c> → <c>fit</c>; an alias of <see cref="CareersRules.FitScore"/>.</summary>
    public const string FitScore = "careers.fit-score";

    /// <summary>FR-387, §4.82: the review pack (<c>application_pack</c>, Markdown).</summary>
    public const string RenderApplication = "careers.render-application";

    /// <summary>FR-389: 0.9.0's <c>submission</c> → <c>application_record</c>; an alias of <see cref="CareersRules.Track"/>.</summary>
    public const string Track = "careers.track";

    /// <summary>FR-390, §4.84: the recent <c>application_record</c>s → <c>digest_stats</c>.</summary>
    public const string DigestStats = "careers.digest-stats";

    /// <summary>The handlers the pack registers (compiled).</summary>
    public static IReadOnlyList<string> All { get; } = [RenderApplication, DigestStats];
}
