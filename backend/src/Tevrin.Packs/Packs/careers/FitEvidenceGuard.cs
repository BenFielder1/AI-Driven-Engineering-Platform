using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>FR-383: <c>careers.fit-evidence</c>, the engine adapter of <see cref="FitRules.Evidence"/>: it validates the
/// fit scorer's <c>fit_assessment</c> (the stage output) against the run's <c>job</c> and pinned <c>master_cv</c>, failing
/// with one reason per finding (fed back to the next attempt).</summary>
public sealed class FitEvidenceGuard(ICareersInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("careers.fit-evidence: there is no fit_assessment to check.");
        }

        var job = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Job, cancellationToken).ConfigureAwait(false);
        var masterCv = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.MasterCv, cancellationToken).ConfigureAwait(false);
        if (job is null || masterCv is null)
        {
            return GuardResult.Fail($"careers.fit-evidence: the run has no {(job is null ? CareersArtifacts.Job : CareersArtifacts.MasterCv)}.");
        }

        try
        {
            var findings = FitRules.Evidence(Job.Read(job), FitAssessment.Read(output.Content), MasterCv.Read(masterCv));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("careers.fit-evidence: " + e.Message);
        }
    }
}
