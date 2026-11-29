namespace Tevrin.Pack.Careers;

/// <summary>FR-383, FR-387, FR-389, FR-390: the stage handler names the careers pack registers. None is external
/// (FR-388: nothing leaves Tevrin).</summary>
public static class CareersHandlerNames
{
    /// <summary>FR-383, §4.79: <c>fit_assessment</c> → <c>fit</c>.</summary>
    public const string FitScore = "careers.fit-score";

    /// <summary>FR-387, §4.82: the review pack (<c>application_pack</c>, Markdown).</summary>
    public const string RenderApplication = "careers.render-application";

    /// <summary>FR-389: <c>submission</c> → <c>application_record</c>.</summary>
    public const string Track = "careers.track";

    /// <summary>FR-390, §4.84: the recent <c>application_record</c>s → <c>digest_stats</c>.</summary>
    public const string DigestStats = "careers.digest-stats";

    public static IReadOnlyList<string> All { get; } = [FitScore, RenderApplication, Track, DigestStats];
}
