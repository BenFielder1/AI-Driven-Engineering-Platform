namespace Tevrin.Pack.Careers;

/// <summary>FR-381–FR-386: the guard names the careers pack registers (namespaced by <see cref="CareersPack.PackId"/>).</summary>
public static class CareersGuardNames
{
    /// <summary>FR-381, §4.80 M1: a requires-guard on <c>scout</c>.</summary>
    public const string MasterCvValid = "careers.master-cv-valid";

    /// <summary>FR-382, §4.78: a veto on <c>scout</c>.</summary>
    public const string DuplicatePosting = "careers.duplicate-posting";

    /// <summary>FR-383, §4.79 E1–E3: validates <c>fit_assessment</c> on <c>assess</c>.</summary>
    public const string FitEvidence = "careers.fit-evidence";

    /// <summary>FR-383, §4.79 F1–F2: a veto on <c>score</c>.</summary>
    public const string FitThreshold = "careers.fit-threshold";

    /// <summary>FR-384, §4.80 T1–T7: validates <c>tailored_cv</c> on <c>tailor</c>.</summary>
    public const string CvTraceability = "careers.cv-traceability";

    /// <summary>FR-386, §4.81 L1–L4: validates <c>cover_letter</c> on <c>letter</c>.</summary>
    public const string LetterTraceability = "careers.letter-traceability";

    public static IReadOnlyList<string> All { get; } =
        [MasterCvValid, DuplicatePosting, FitEvidence, FitThreshold, CvTraceability, LetterTraceability];
}
