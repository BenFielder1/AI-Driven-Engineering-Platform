namespace Tevrin.Packs.Careers;

/// <summary>FR-381–FR-386: the careers pack's 0.9.0 and 1.0.0 guard names (namespaced by <see cref="CareersPack.PackId"/>).
/// FR-518 (1.0.0) and FR-621 (1.1.0): each is now an alias of the rule that replaced it (<see cref="CareersRules.Aliases"/>),
/// which no class implements, so runs pinned to earlier definitions still run (FR-627).</summary>
public static class CareersGuardNames
{
    /// <summary>FR-381, §4.80 M1: 0.9.0's requires-guard on <c>scout</c>; an alias of <see cref="CareersRules.MasterCvValid"/>.</summary>
    public const string MasterCvValid = "careers.master-cv-valid";

    /// <summary>FR-382, §4.78: 1.0.0's veto on <c>scout</c>; an alias of <see cref="CareersRules.DuplicatePosting"/>.</summary>
    public const string DuplicatePosting = "careers.duplicate-posting";

    /// <summary>FR-383, §4.79 E1–E3: 1.0.0's check of <c>fit_assessment</c> on <c>assess</c>; an alias of
    /// <see cref="CareersRules.FitEvidence"/> (1.1.0: an unparsable output's finding no longer quotes the parser, §4.130).</summary>
    public const string FitEvidence = "careers.fit-evidence";

    /// <summary>FR-383, §4.79 F1–F2: 0.9.0's veto on <c>score</c>; an alias of <see cref="CareersRules.FitThreshold"/>.</summary>
    public const string FitThreshold = "careers.fit-threshold";

    /// <summary>FR-384, §4.80 T1–T7: 1.0.0's check of <c>tailored_cv</c>; an alias of <see cref="CareersRules.CvTraceability"/>.</summary>
    public const string CvTraceability = "careers.cv-traceability";

    /// <summary>FR-386, §4.81 L1–L4: 1.0.0's check of <c>cover_letter</c>; an alias of <see cref="CareersRules.LetterTraceability"/>.</summary>
    public const string LetterTraceability = "careers.letter-traceability";

}
