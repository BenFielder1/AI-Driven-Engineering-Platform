namespace Tevrin.Packs.Careers;

/// <summary>FR-383, FR-387, FR-389, FR-390: the careers pack's stage handler names. None is external (FR-388: nothing leaves
/// Tevrin). FR-518 (1.0.0) and FR-621 (1.1.0): each is now an alias of the computation or template that replaced it
/// (<see cref="CareersRules.Aliases"/>), which no class implements, so runs pinned to earlier definitions still run (FR-627).</summary>
public static class CareersHandlerNames
{
    /// <summary>FR-383, §4.79: 0.9.0's <c>fit_assessment</c> → <c>fit</c>; an alias of <see cref="CareersRules.FitScore"/>.</summary>
    public const string FitScore = "careers.fit-score";

    /// <summary>FR-387, §4.82: 1.0.0's review pack handler; an alias of <see cref="CareersRules.RenderApplication"/>.</summary>
    public const string RenderApplication = "careers.render-application";

    /// <summary>FR-389: 0.9.0's <c>submission</c> → <c>application_record</c>; an alias of <see cref="CareersRules.Track"/>.</summary>
    public const string Track = "careers.track";

    /// <summary>FR-390, §4.84: 1.0.0's digest stats handler; an alias of <see cref="CareersRules.DigestStats"/>.</summary>
    public const string DigestStats = "careers.digest-stats";

}
