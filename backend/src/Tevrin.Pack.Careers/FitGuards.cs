using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Careers;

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

/// <summary>FR-383: <c>careers.fit-score</c>, the engine adapter of <see cref="FitRules.Score"/>: it reads the run's
/// <c>job</c> and <c>fit_assessment</c> and completes with the <c>fit</c> JSON as its output.</summary>
public sealed class FitScoreHandler(ICareersInputsSource inputs) : IStageHandler
{
    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var job = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Job, cancellationToken).ConfigureAwait(false);
        var assessment = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.FitAssessment, cancellationToken).ConfigureAwait(false);
        if (job is null || assessment is null)
        {
            return CareersHandlerResults.Failed($"careers.fit-score: the run has no {(job is null ? CareersArtifacts.Job : CareersArtifacts.FitAssessment)}.");
        }

        try
        {
            return CareersHandlerResults.Completed(FitRules.Score(Job.Read(job), FitAssessment.Read(assessment)).ToJson());
        }
        catch (FormatException e)
        {
            return CareersHandlerResults.Failed("careers.fit-score: " + e.Message);
        }
    }
}

/// <summary>FR-383: <c>careers.fit-threshold</c>, the engine adapter of <see cref="FitRules.Threshold"/> (a veto on
/// <c>score</c>): it reads the run's <c>fit</c>, pinned <c>search_profile</c> and <c>job_posting</c>.</summary>
public sealed class FitThresholdGuard(ICareersInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var fit = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.Fit, cancellationToken).ConfigureAwait(false);
        if (fit is null)
        {
            return GuardResult.Fail("careers.fit-threshold: the run has no fit.");
        }

        var profile = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.SearchProfile, cancellationToken).ConfigureAwait(false);
        var posting = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.JobPosting, cancellationToken).ConfigureAwait(false);
        try
        {
            var findings = FitRules.Threshold(
                FitResult.Read(fit),
                profile is null ? SearchProfile.Default : SearchProfile.Read(profile),
                posting is not null && JobPosting.Read(posting).IgnoreFitThreshold);
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("careers.fit-threshold: " + e.Message);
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
