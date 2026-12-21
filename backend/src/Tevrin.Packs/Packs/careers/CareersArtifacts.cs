namespace Tevrin.Packs.Careers;

/// <summary>FR-379, FR-390: the artifact keys of <c>job-application</c> and <c>job-digest</c>.</summary>
public static class CareersArtifacts
{
    /// <summary>Project scope, approval required, pinned at run start (FR-352).</summary>
    public const string MasterCv = "master_cv";

    /// <summary>Project scope, pinned; read only by the render handler, never an agent input (§8, D-0.9.0-7).</summary>
    public const string CandidateContact = "candidate_contact";

    /// <summary>Project scope, pinned.</summary>
    public const string SearchProfile = "search_profile";

    /// <summary>The run's input (the webhook trigger's payload).</summary>
    public const string JobPosting = "job_posting";

    /// <summary>The input the run waits on after approval (<c>Mark sent</c>).</summary>
    public const string Submission = "submission";

    public const string Job = "job";

    public const string FitAssessment = "fit_assessment";

    public const string Fit = "fit";

    public const string TailoredCv = "tailored_cv";

    public const string CoverLetter = "cover_letter";

    /// <summary>For review: Markdown, approval required.</summary>
    public const string ApplicationPack = "application_pack";

    public const string ApplicationRecord = "application_record";

    /// <summary><c>job-digest</c>: the stats (§4.84).</summary>
    public const string DigestStats = "digest_stats";

    /// <summary><c>job-digest</c>: the written digest (Markdown).</summary>
    public const string Digest = "digest";

    /// <summary>The JSON artifacts, each with a schema in <c>artifacts/</c>.</summary>
    public static IReadOnlyList<string> Json { get; } =
    [
        MasterCv, CandidateContact, SearchProfile, JobPosting, Submission, Job, FitAssessment, Fit, TailoredCv, CoverLetter,
        ApplicationRecord, DigestStats,
    ];

    /// <summary>The Markdown artifacts (no schema).</summary>
    public static IReadOnlyList<string> Markdown { get; } = [ApplicationPack, Digest];

    /// <summary>The project-scope sources of truth (FR-352).</summary>
    public static IReadOnlyList<string> ProjectScope { get; } = [MasterCv, CandidateContact, SearchProfile];

    /// <summary>The JSON Schema file a JSON artifact names.</summary>
    public static string SchemaOf(string artifactKey) => artifactKey + ".schema.json";
}
