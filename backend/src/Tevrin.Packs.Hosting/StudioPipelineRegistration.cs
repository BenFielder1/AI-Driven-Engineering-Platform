using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Pack.Studio;

namespace Tevrin.Packs.Hosting;

/// <summary>
/// FR-398–FR-405: the content studio pack in the host. It registers the pack (its definition, schemas and prompts), binds
/// its guards and handler by name, and implements what they read besides the engine's facts
/// (<see cref="StudioInputsSource"/>, <see cref="StudioTopicHistorySource"/>). Its agent stages run on the generic agent
/// stage job with the generic hooks (budget, token accounting, audit and redaction, D-0.8.0-7). Nothing is external: the
/// pack has no tools and no external handlers (FR-405). FR-518 (1.0.0): the brief limits are the pack's rule, which the
/// engine runs (and reads its declared inputs for); only the guards and handler that stay compiled are
/// bound here.
/// </summary>
internal static class StudioPipelineRegistration
{
    public static IServiceCollection AddStudioPipelines(this IServiceCollection services)
    {
        services.AddPipelinePack<StudioPack>();
        services.AddScoped<IStudioInputsSource, StudioInputsSource>();
        services.AddScoped<ITopicHistorySource, StudioTopicHistorySource>();

        services.AddPipelineGuard<RepeatTopicGuard>(StudioGuardNames.RepeatTopic);
        services.AddPipelineGuard<ResearchGroundingGuard>(StudioGuardNames.ResearchGrounding);
        services.AddPipelineGuard<ScriptTraceabilityGuard>(StudioGuardNames.ScriptTraceability);
        services.AddPipelineGuard<PackageRulesGuard>(StudioGuardNames.PackageRules);

        services.AddPipelineStageHandler<RenderHandler>(StudioHandlerNames.Render);
        return services;
    }
}

/// <summary>
/// FR-398, FR-352: the studio guards' and handler's reads. <c>channel_profile</c> is the version the run pinned at its
/// start; any other key is the run's newest current plain version (no variant or map item; not superseded, invalidated,
/// rejected or corrupted, a failed integrity check counting as corrupted, FR-20). For <c>package</c> that is the chosen
/// variant the engine promoted (FR-349). FR-405: the fact-checker's warnings are those stored on the agent run that
/// produced the run's current <c>script</c> (so a rejected attempt's never count).
/// </summary>
public sealed class StudioInputsSource(IEngineDbContext db) : PackInputsSource(db), IStudioInputsSource
{
    public async Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifactKey);
        var run = await FindRunAsync(runId, cancellationToken);
        return run is null ? null : await PinnedOrCurrentAsync(run, artifactKey, cancellationToken);
    }

    public async Task<IReadOnlyList<ScriptWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await FindRunAsync(runId, cancellationToken);
        if (run is null || await CurrentAsync(run, StudioArtifacts.Script, cancellationToken) is not { AgentRunId: { } agentRunId })
        {
            return [];
        }

        var stored = await StoredFindingsAsync(agentRunId, runId, cancellationToken);
        return Warnings(stored, (path, claim, reason) => new ScriptWarning(path, claim, reason));
    }
}

/// <summary>
/// FR-401, §4.89 V1: the repeat veto's history: the run's own start, and every other completed <c>content-studio</c> run of
/// its project that completed no more than 365 days before it started (the veto applies the window, status and outcome
/// rules itself too), each with its start, status, completion, outcome and current <c>topic</c>.
/// </summary>
public sealed class StudioTopicHistorySource(IEngineDbContext db) : ITopicHistorySource
{
    public async Task<TopicHistory?> ReadAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var run = await db.PipelineRuns.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == context.RunId && r.ProjectId == context.ProjectId, cancellationToken);
        if (run is null)
        {
            return null;
        }

        var (projectId, runId, since) = (run.ProjectId, run.Id, run.StartedAt.AddDays(-RepeatTopicRules.WindowDays));
        var others = await db.PipelineRuns.AsNoTracking()
            .Where(r => r.ProjectId == projectId && r.PipelineId == StudioPack.PipelineId && r.Id != runId
                && r.Status == GenericRunStatus.Completed && (r.CompletedAt ?? r.StartedAt) >= since)
            .OrderBy(r => r.StartedAt).ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);

        // One read of the other runs' topics (the engine's runs have no subject, so a run's rows carry its id).
        var ids = others.Select(o => o.Id).ToList();
        var rows = ids.Count == 0
            ? []
            : await db.Artifacts.AsNoTracking()
                .Where(a => a.ProjectId == projectId && a.PipelineRunId != null && ids.Contains(a.PipelineRunId.Value) && a.Type == StudioArtifacts.Topic
                    && a.Variant == null && a.ItemIndex == null
                    && a.Status != ArtifactStatus.Superseded && a.Status != ArtifactStatus.Invalidated
                    && a.Status != ArtifactStatus.Rejected && a.Status != ArtifactStatus.Corrupted)
                .ToListAsync(cancellationToken);
        var current = rows
            .Where(PackInputsSource.Intact)
            .GroupBy(a => a.PipelineRunId!.Value)
            .ToDictionary(g => g.Key, g => g.MaxBy(a => a.Version)!.Content);

        return new TopicHistory(
            run.StartedAt,
            [.. others.Select(o => new PriorTopic(o.Id, o.StartedAt, o.Status, o.CompletedAt, o.Outcome, current.GetValueOrDefault(o.Id)))]);
    }
}
