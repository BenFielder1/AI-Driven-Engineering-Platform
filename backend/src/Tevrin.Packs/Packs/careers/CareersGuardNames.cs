namespace Tevrin.Packs.Careers;

/// <summary>FR-381–FR-386: the careers pack's guard names (namespaced by <see cref="CareersPack.PackId"/>). FR-518 (1.0.0):
/// <see cref="All"/> are the guards that stay compiled; the others are 0.9.0 names, now aliases of the rules that replaced
/// them (<see cref="CareersRules.Aliases"/>), which no class implements.</summary>
public static class CareersGuardNames
{
    /// <summary>FR-381, §4.80 M1: 0.9.0's requires-guard on <c>scout</c>; an alias of <see cref="CareersRules.MasterCvValid"/>.</summary>
    public const string MasterCvValid = "careers.master-cv-valid";

    /// <summary>FR-382, §4.78: a veto on <c>scout</c>.</summary>
    public const string DuplicatePosting = "careers.duplicate-posting";

    /// <summary>FR-383, §4.79 E1–E3: validates <c>fit_assessment</c> on <c>assess</c>. Stays compiled (D-1.0.0-58): its
    /// finding for an unparsable output quotes the JSON parser's message, which a rule can't.</summary>
    public const string FitEvidence = "careers.fit-evidence";

    /// <summary>FR-383, §4.79 F1–F2: 0.9.0's veto on <c>score</c>; an alias of <see cref="CareersRules.FitThreshold"/>.</summary>
    public const string FitThreshold = "careers.fit-threshold";

    /// <summary>FR-384, §4.80 T1–T7: validates <c>tailored_cv</c> on <c>tailor</c>.</summary>
    public const string CvTraceability = "careers.cv-traceability";

    /// <summary>FR-386, §4.81 L1–L4: validates <c>cover_letter</c> on <c>letter</c>.</summary>
    public const string LetterTraceability = "careers.letter-traceability";

    /// <summary>The guards the pack registers (compiled).</summary>
    public static IReadOnlyList<string> All { get; } = [DuplicatePosting, FitEvidence, CvTraceability, LetterTraceability];
}
