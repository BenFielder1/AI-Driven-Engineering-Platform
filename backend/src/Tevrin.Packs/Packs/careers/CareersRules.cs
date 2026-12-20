namespace Tevrin.Packs.Careers;

/// <summary>
/// FR-518 (1.0.0, §4.121) and FR-621 (1.1.0, §4.130): the careers rules, embedded as <c>rules/&lt;key&gt;.rule.yaml</c>, and
/// FR-519's and FR-627's aliases from each 0.9.0 or 1.0.0 guard or handler name they replaced. A run pinned to the 0.9.0 <c>job-application</c> definition runs these
/// rules where it names the old names, and a check rule's findings keep the old name (<c>careers.fit-threshold: F1: …</c>).
/// </summary>
public static class CareersRules
{
    /// <summary>FR-381, §4.80 M1–M3: a requires-rule on <c>scout</c> (was <see cref="CareersGuardNames.MasterCvValid"/>).</summary>
    public const string MasterCvValid = "master-cv-valid";

    /// <summary>FR-383, §4.79: <c>fit_assessment</c> → <c>fit</c>, a computation (was <see cref="CareersHandlerNames.FitScore"/>).</summary>
    public const string FitScore = "fit-score";

    /// <summary>FR-383, §4.79 F1–F2: a veto on <c>score</c> (was <see cref="CareersGuardNames.FitThreshold"/>).</summary>
    public const string FitThreshold = "fit-threshold";

    /// <summary>FR-389: <c>submission</c> → <c>application_record</c>, a computation (was <see cref="CareersHandlerNames.Track"/>).</summary>
    public const string Track = "track";

    /// <summary>FR-383, §4.79 E1–E3: validates <c>fit_assessment</c> on <c>assess</c> (1.1.0, FR-621: was
    /// <see cref="CareersGuardNames.FitEvidence"/>).</summary>
    public const string FitEvidence = "fit-evidence";

    /// <summary>FR-384, §4.80 T1–T7: validates <c>tailored_cv</c> on <c>tailor</c> (1.1.0, FR-621).</summary>
    public const string CvTraceability = "cv-traceability";

    /// <summary>FR-386, §4.81 L1–L4: validates <c>cover_letter</c> on <c>letter</c> (1.1.0, FR-621).</summary>
    public const string LetterTraceability = "letter-traceability";

    /// <summary>FR-382, §4.78 D1: a veto on <c>scout</c> (1.1.0, FR-621).</summary>
    public const string DuplicatePosting = "duplicate-posting";

    /// <summary>FR-387, §4.82: the review pack (<c>application_pack</c>), a template (1.1.0, FR-621).</summary>
    public const string RenderApplication = "render-application";

    /// <summary>FR-390, §4.84: the recent <c>application_record</c>s → <c>digest_stats</c> (1.1.0, FR-621).</summary>
    public const string DigestStats = "digest-stats";

    /// <summary>The rule keys, in registration order.</summary>
    public static IReadOnlyList<string> All { get; } = [MasterCvValid, FitScore, FitThreshold, Track, FitEvidence, CvTraceability, LetterTraceability, DuplicatePosting, RenderApplication, DigestStats];

    /// <summary>FR-519: each converted 0.9.0 name and the rule that replaced it.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CareersGuardNames.MasterCvValid] = MasterCvValid,
        [CareersHandlerNames.FitScore] = FitScore,
        [CareersGuardNames.FitThreshold] = FitThreshold,
        [CareersHandlerNames.Track] = Track,
        [CareersGuardNames.DuplicatePosting] = DuplicatePosting,
        [CareersGuardNames.FitEvidence] = FitEvidence,
        [CareersGuardNames.CvTraceability] = CvTraceability,
        [CareersGuardNames.LetterTraceability] = LetterTraceability,
        [CareersHandlerNames.RenderApplication] = RenderApplication,
        [CareersHandlerNames.DigestStats] = DigestStats,
    };
}
