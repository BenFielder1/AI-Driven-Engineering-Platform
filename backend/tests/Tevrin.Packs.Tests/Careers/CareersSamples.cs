using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>The §4 worked examples' artifacts, and fakes of the host's inputs sources.</summary>
internal static class CareersSamples
{
    /// <summary>§4.80: master role <c>acme</c> (Acme Ltd, Senior Engineer, 2021-03 to 2024-06) with achievement
    /// <c>acme-a2</c> "Contributed to the CI migration, cutting build time by 40%", plus a second role, education, a
    /// certification and skills.</summary>
    public const string MasterCv = """
        {
          "person": { "name": "Alex Morgan", "headline": "Senior Engineer" },
          "summary": [ { "id": "sum-1", "text": "Backend engineer with 8 years of experience." } ],
          "roles": [
            {
              "id": "acme", "employer": "Acme Ltd", "title": "Senior Engineer", "start": "2021-03", "end": "2024-06",
              "achievements": [
                { "id": "acme-a1", "text": "Built the payments API serving 1,200 requests a second", "skills": ["C#"], "metrics": ["99.95% uptime"] },
                { "id": "acme-a2", "text": "Contributed to the CI migration, cutting build time by 40%", "skills": ["GitHub Actions"] }
              ]
            },
            {
              "id": "globex", "employer": "Globex", "title": "Engineer", "start": "2017-09", "end": "2021-02",
              "achievements": [ { "id": "globex-a1", "text": "Moved 3 services to Kubernetes", "skills": ["Kubernetes"] } ]
            }
          ],
          "education": [ { "id": "edu-leeds", "institution": "University of Leeds", "qualification": "BSc Computer Science", "start": "2014-09", "end": "2017-06" } ],
          "certifications": [ { "id": "cert-aws", "name": "AWS Certified Developer", "issuer": "Amazon Web Services", "date": "2022-05" } ],
          "projects": [ { "id": "proj-cli", "name": "tidy-cli", "description": "An open-source formatter" } ],
          "skills": [ { "id": "skill-csharp", "name": "C#", "years": 8 }, { "id": "skill-k8s", "name": "Kubernetes", "years": 4 }, { "id": "skill-ci", "name": "CI/CD" } ]
        }
        """;

    public const string Contact = """
        { "name": "Alex Morgan", "email": "alex@example.com", "phone": "+44 7700 900123", "location": "Leeds, UK",
          "links": ["https://github.com/alexm", "https://alexm.dev"] }
        """;

    public const string Job = """
        {
          "company": "Initech", "title": "Platform Engineer", "summary": "Run the platform.",
          "applyUrl": "https://initech.example/apply",
          "requirements": [
            { "id": "r1", "text": "C# services", "kind": "must" },
            { "id": "r2", "text": "CI/CD pipelines", "kind": "must" },
            { "id": "r3", "text": "Kubernetes", "kind": "nice" }
          ]
        }
        """;

    public const string JobPosting = """
        { "text": "Initech is hiring a Platform Engineer.", "url": "https://www.Initech.example/jobs/42/?utm_source=li#apply" }
        """;

    public const string Fit = """
        { "score": 94, "band": "strong", "counts": { "met": 3, "partial": 1, "missing": 0 }, "mustMissing": [], "dealBreakersHit": [] }
        """;

    /// <summary>§4.80 attempt 3: the title fixed, and "Helped migrate CI, cutting build time by 40%".</summary>
    public static string TailoredCv(string title = "Senior Engineer", string bullet = "Helped migrate CI, cutting build time by 40%") => $$"""
        {
          "headline": "Senior Engineer, payments and CI",
          "summary": [ { "text": "Backend engineer with 8 years of experience.", "sources": ["sum-1"] } ],
          "experience": [
            {
              "roleId": "acme", "employer": "Acme Ltd", "title": "{{title}}", "start": "2021-03", "end": "2024-06",
              "bullets": [
                { "text": "Built the payments API serving 1,200 requests a second", "sources": ["acme-a1"] },
                { "text": "{{bullet}}", "sources": ["acme-a2"] }
              ]
            },
            {
              "roleId": "globex", "employer": "Globex", "title": "Engineer", "start": "2017-09", "end": "2021-02",
              "bullets": [ { "text": "Moved 3 services to Kubernetes", "sources": ["globex-a1"] } ]
            }
          ],
          "education": [ { "institution": "University of Leeds", "qualification": "BSc Computer Science", "start": "2014-09", "end": "2017-06", "sources": ["edu-leeds"] } ],
          "certifications": [ { "name": "AWS Certified Developer", "issuer": "Amazon Web Services", "date": "2022-05", "sources": ["cert-aws"] } ],
          "skills": [ { "name": "C#", "sources": ["skill-csharp"] }, { "name": "GitHub Actions", "sources": ["acme-a2"] } ]
        }
        """;

    /// <summary>A neutral sentence (13 words, no numbers, no company cue).</summary>
    public const string Filler = "I care about reliable systems, careful testing and clear, kind documentation for colleagues.";

    /// <summary>A cover letter that passes L1–L4 (35 words plus 13 per filler sentence: 191 by default).</summary>
    public static string CoverLetter(string opening = "I am writing to apply for the Platform Engineer role with Initech.", string evidence = "In my role with Acme Ltd I contributed to the CI migration, cutting build time by 40%.", int fillers = 12) => $$"""
        {
          "greeting": "Dear Initech hiring team,",
          "paragraphs": [
            { "text": "{{opening}}", "sources": ["job:r1"] },
            { "text": "{{evidence}}", "sources": ["acme-a2"] },
            { "text": "{{string.Join(' ', Enumerable.Repeat(Filler, fillers))}}", "sources": [] }
          ],
          "signOff": "Kind regards,"
        }
        """;

    public static GuardContext Guard(Guid runId, string stageId, string? outputKey = null, string? output = null) =>
        new(runId, Guid.CreateVersion7(), stageId, ApprovalMode.Advisory,
            output is null ? FactBag.Empty : FactBag.Empty.With(new StageOutputFact(outputKey!, ArtifactFormat.Json, output)));

    public static StageHandlerContext Handler(Guid runId, string stageId, FactBag? facts = null) =>
        new(runId, Guid.CreateVersion7(), stageId, facts ?? FactBag.Empty);
}

/// <summary>A fake <see cref="ICareersInputsSource"/>: the run's artifacts by key, and the fact-checker's warnings.</summary>
internal sealed class FakeInputs(Dictionary<string, string> artifacts, IReadOnlyList<FactCheckWarning>? warnings = null) : ICareersInputsSource
{
    public List<(Guid RunId, string Key)> Reads { get; } = [];

    public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken)
    {
        Reads.Add((runId, artifactKey));
        return Task.FromResult(artifacts.TryGetValue(artifactKey, out var content) ? content : null);
    }

    public Task<IReadOnlyList<FactCheckWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken) =>
        Task.FromResult(warnings ?? []);
}

/// <summary>A fake <see cref="IPostingHistorySource"/>.</summary>
internal sealed class FakeHistory(PostingHistory? history) : IPostingHistorySource
{
    public Task<PostingHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken) => Task.FromResult(history);
}
