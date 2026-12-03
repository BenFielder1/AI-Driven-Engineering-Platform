using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Pack.Careers;

namespace Tevrin.Packs.Hosting;

/// <summary>
/// FR-378–FR-390: the job applications pack in the host. It registers the pack (its two definitions, schemas and prompts),
/// binds its guards and handlers by name, and implements what they read besides the engine's facts
/// (<see cref="CareersInputsSource"/>, <see cref="CareersPostingHistorySource"/>). The fact-checker's
/// <c>{{STAGE_ID}}</c> comes from <see cref="CareersStageContextProvider"/> (FR-385, D-0.9.0-13). Its agent stages run on
/// the generic agent stage job with the generic hooks (budget, token accounting, audit and redaction, D-0.8.0-7). Nothing
/// is external: the pack has no tools and no external handlers (FR-388).
/// </summary>
internal static class CareersPipelineRegistration
{
    public static IServiceCollection AddCareersPipelines(this IServiceCollection services)
    {
        services.AddPipelinePack<CareersPack>();
        services.AddScoped<ICareersInputsSource, CareersInputsSource>();
        services.AddScoped<IPostingHistorySource, CareersPostingHistorySource>();
        services.AddScoped<IAgentContextProvider>(_ => new CareersStageContextProvider(CareersPack.ApplicationPipelineId));
        services.AddScoped<IAgentContextProvider>(_ => new CareersStageContextProvider(CareersPack.DigestPipelineId));

        services.AddPipelineGuard<MasterCvValidGuard>(CareersGuardNames.MasterCvValid);
        services.AddPipelineGuard<DuplicatePostingGuard>(CareersGuardNames.DuplicatePosting);
        services.AddPipelineGuard<FitEvidenceGuard>(CareersGuardNames.FitEvidence);
        services.AddPipelineGuard<FitThresholdGuard>(CareersGuardNames.FitThreshold);
        services.AddPipelineGuard<CvTraceabilityGuard>(CareersGuardNames.CvTraceability);
        services.AddPipelineGuard<LetterTraceabilityGuard>(CareersGuardNames.LetterTraceability);

        services.AddPipelineStageHandler<FitScoreHandler>(CareersHandlerNames.FitScore);
        services.AddPipelineStageHandler<RenderApplicationHandler>(CareersHandlerNames.RenderApplication);
        services.AddPipelineStageHandler<TrackHandler>(CareersHandlerNames.Track);
        services.AddPipelineStageHandler<DigestStatsHandler>(CareersHandlerNames.DigestStats);
        return services;
    }
}

/// <summary>
/// FR-378, FR-352: the careers guards' and handlers' reads. A project-scope key (<c>master_cv</c>,
/// <c>candidate_contact</c>, <c>search_profile</c>) is the version the run pinned at its start, never a newer one; any other
/// key is the run's newest current version: not superseded, invalidated, rejected or corrupted (a failed integrity check
/// counts as corrupted, FR-20). FR-387: the fact-checker's warnings are those stored on the agent runs that produced the
/// run's current <c>tailored_cv</c> and <c>cover_letter</c> (so a rejected attempt's never count).
/// </summary>
public sealed class CareersInputsSource(IEngineDbContext db) : PackInputsSource(db), ICareersInputsSource
{
    private static readonly (string Stage, string Key)[] CheckedOutputs =
        [("tailor", CareersArtifacts.TailoredCv), ("letter", CareersArtifacts.CoverLetter)];

    public async Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifactKey);
        var run = await FindRunAsync(runId, cancellationToken);
        return run is null ? null : await PinnedOrCurrentAsync(run, artifactKey, cancellationToken);
    }

    public async Task<IReadOnlyList<FactCheckWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await FindRunAsync(runId, cancellationToken);
        if (run is null)
        {
            return [];
        }

        var warnings = new List<FactCheckWarning>();
        foreach (var (stage, key) in CheckedOutputs)
        {
            if (await CurrentAsync(run, key, cancellationToken) is not { AgentRunId: { } agentRunId })
            {
                continue;
            }

            var stored = await StoredFindingsAsync(agentRunId, runId, cancellationToken);
            warnings.AddRange(Warnings(stored, (path, claim, reason) => new FactCheckWarning(stage, path, claim, reason)));
        }

        return warnings;
    }
}

/// <summary>
/// FR-382, §4.78: the duplicate veto's history: the run's own start, and every other <c>job-application</c> run of its
/// project started in the 180 days before it (D-0.9.0-11; the veto applies the window and the status rules itself), each
/// with its start, generic status and current <c>job_posting</c> and <c>job</c>.
/// </summary>
public sealed class CareersPostingHistorySource(IEngineDbContext db) : IPostingHistorySource
{
    public async Task<PostingHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var run = await db.PipelineRuns.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == context.RunId && r.ProjectId == context.ProjectId, cancellationToken);
        if (run is null)
        {
            return null;
        }

        var (projectId, runId, since) = (run.ProjectId, run.Id, run.StartedAt.AddDays(-DuplicatePostingRules.WindowDays));
        var others = await db.PipelineRuns.AsNoTracking()
            .Where(r => r.ProjectId == projectId && r.PipelineId == CareersPack.ApplicationPipelineId && r.Id != runId && r.StartedAt >= since)
            .OrderBy(r => r.StartedAt).ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

        // One read of the other runs' postings and jobs (the engine's runs have no subject, so a run's rows carry its id).
        var ids = others.Select(o => o.Id).ToList();
        string[] keys = [CareersArtifacts.JobPosting, CareersArtifacts.Job];
        var rows = ids.Count == 0
            ? []
            : await db.Artifacts.AsNoTracking()
                .Where(a => a.ProjectId == projectId && a.PipelineRunId != null && ids.Contains(a.PipelineRunId.Value) && keys.Contains(a.Type)
                    && a.Variant == null && a.ItemIndex == null
                    && a.Status != ArtifactStatus.Superseded && a.Status != ArtifactStatus.Invalidated
                    && a.Status != ArtifactStatus.Rejected && a.Status != ArtifactStatus.Corrupted)
                .ToListAsync(cancellationToken);
        var current = rows
            .Where(PackInputsSource.Intact)
            .GroupBy(a => (a.PipelineRunId!.Value, a.Type))
            .ToDictionary(g => g.Key, g => g.MaxBy(a => a.Version)!.Content);

        return new PostingHistory(
            run.StartedAt,
            [.. others.Select(o => new PriorPosting(
                o.Id,
                o.StartedAt,
                o.Status,
                current.GetValueOrDefault((o.Id, CareersArtifacts.JobPosting)),
                current.GetValueOrDefault((o.Id, CareersArtifacts.Job))))]);
    }
}

/// <summary>
/// FR-385, D-0.9.0-13: the <c>stage_id</c> context of a careers pipeline's agents: the id of the stage the agent runs on
/// (for the shared fact-checker prompt, <c>tailor</c> or <c>letter</c>). The engine doesn't put the stage id in a prompt
/// itself; the pack registers the context name (<see cref="CareersPrompts.StageIdContext"/>).
/// </summary>
public sealed class CareersStageContextProvider(string pipelineId) : IAgentContextProvider
{
    public string PipelineId => pipelineId;

    public Task<IReadOnlyList<AgentContextSection>> GetContextAsync(AgentContextRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult<IReadOnlyList<AgentContextSection>>([new AgentContextSection(CareersPrompts.StageIdContext, request.StageId)]);
    }
}
