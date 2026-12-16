using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>
/// FR-387: <c>careers.render-application</c>, the engine adapter of <see cref="ApplicationRenderer"/>. It reads the run's
/// <c>tailored_cv</c>, <c>cover_letter</c>, pinned <c>candidate_contact</c>, <c>job</c>, <c>fit</c> and <c>job_posting</c>
/// (for the posting URL), and the fact-checker's warnings, and completes with the <c>application_pack</c> Markdown as its
/// output. This is the only reader of <c>candidate_contact</c> (§8).
/// </summary>
public sealed class RenderApplicationHandler(ICareersInputsSource inputs) : IStageHandler
{
    private static readonly string[] Required =
        [CareersArtifacts.TailoredCv, CareersArtifacts.CoverLetter, CareersArtifacts.CandidateContact, CareersArtifacts.Job, CareersArtifacts.Fit];

    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var read = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in Required.Append(CareersArtifacts.JobPosting))
        {
            read[key] = await inputs.ReadArtifactAsync(context.RunId, key, cancellationToken).ConfigureAwait(false);
        }

        if (Required.FirstOrDefault(k => read[k] is null) is { } missing)
        {
            return CareersHandlerResults.Failed($"careers.render-application: the run has no {missing}.");
        }

        var warnings = await inputs.ReadFactCheckWarningsAsync(context.RunId, cancellationToken).ConfigureAwait(false);
        try
        {
            var job = Job.Read(read[CareersArtifacts.Job]);
            var posting = read[CareersArtifacts.JobPosting] is { } p ? JobPosting.Read(p) : null;
            return CareersHandlerResults.Completed(ApplicationRenderer.Render(new ApplicationInputs(
                TailoredCv.Read(read[CareersArtifacts.TailoredCv]),
                CoverLetter.Read(read[CareersArtifacts.CoverLetter]),
                CandidateContact.Read(read[CareersArtifacts.CandidateContact]),
                job,
                FitResult.Read(read[CareersArtifacts.Fit]),
                posting?.Url ?? job.ApplyUrl,
                warnings)));
        }
        catch (FormatException e)
        {
            return CareersHandlerResults.Failed("careers.render-application: " + e.Message);
        }
    }
}

/// <summary>The careers handlers' results: completed with an output (D-0.8.0-25 <see cref="StageHandlerResult.Output"/>),
/// or failed with <c>VALIDATION</c>.</summary>
internal static class CareersHandlerResults
{
    public static StageHandlerResult Completed(string output) => new(StageHandlerOutcome.Completed) { Output = output };

    public static StageHandlerResult Failed(string message) => new(StageHandlerOutcome.Failed, message);
}
