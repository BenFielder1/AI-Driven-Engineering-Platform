using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Pack.Studio;

namespace Tevrin.Api.Pipelines;

/// <summary>
/// FR-398–FR-405: the content studio pack in the host. It registers the pack (its definition, schemas and prompts), binds
/// its guards and handler by name, and implements what they read besides the engine's facts
/// (<see cref="StudioInputsSource"/>, <see cref="StudioTopicHistorySource"/>). Its agent stages run on the generic agent
/// stage job with the generic hooks (budget, token accounting, audit and redaction, D-0.8.0-7). Nothing is external: the
/// pack has no tools and no external handlers (FR-405).
/// </summary>
public static class StudioPipelineRegistration
{
    public static IServiceCollection AddStudioPipelines(this IServiceCollection services)
    {
        services.AddPipelinePack<StudioPack>();
        services.AddScoped<IStudioInputsSource, StudioInputsSource>();
        services.AddScoped<ITopicHistorySource, StudioTopicHistorySource>();

        services.AddPipelineGuard<BriefLimitsGuard>(StudioGuardNames.BriefLimits);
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
public sealed class StudioInputsSource(IEngineDbContext db) : IStudioInputsSource
{
    public async Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(artifactKey);
        var run = await db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        if (run is null)
        {
            return null;
        }

        if (run.PinnedArtifacts.ContainsKey(artifactKey))
        {
            var pinned = await ProjectArtifacts.PinnedAsync(db, run, [artifactKey], cancellationToken);
            return pinned.FirstOrDefault(a => a.Type == artifactKey && Intact(a))?.Content;
        }

        return (await CurrentAsync(db, run, artifactKey, cancellationToken))?.Content;
    }

    public async Task<IReadOnlyList<ScriptWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        if (run is null || await CurrentAsync(db, run, StudioArtifacts.Script, cancellationToken) is not { AgentRunId: { } agentRunId })
        {
            return [];
        }

        var stored = await db.AgentRuns.AsNoTracking()
            .Where(r => r.Id == agentRunId && r.PipelineRunId == runId)
            .Select(r => r.ValidatorFindings)
            .FirstOrDefaultAsync(cancellationToken);
        return Warnings(stored);
    }

    /// <summary>The run's newest current plain version of <paramref name="key"/>, or <c>null</c>.</summary>
    internal static async Task<Artifact?> CurrentAsync(IEngineDbContext db, PipelineRun run, string key, CancellationToken cancellationToken)
    {
        var versions = await db.Artifacts.AsNoTracking()
            .Where(AgentStageScope.InSubject(run))
            .Where(a => a.Type == key && a.Variant == null && a.ItemIndex == null
                && a.Status != ArtifactStatus.Superseded && a.Status != ArtifactStatus.Invalidated
                && a.Status != ArtifactStatus.Rejected && a.Status != ArtifactStatus.Corrupted)
            .OrderByDescending(a => a.Version)
            .ToListAsync(cancellationToken);
        return versions.FirstOrDefault(Intact);
    }

    internal static bool Intact(Artifact artifact) =>
        ArtifactRules.IntegrityOf(artifact.Status, artifact.Content, artifact.ContentHash) == ArtifactIntegrity.Ok;

    /// <summary>The <c>warning</c> findings of an agent run's stored validator findings (FR-350's
    /// <c>[{ agent, path?, claim?, reason, severity }]</c>), in the order stored.</summary>
    internal static IReadOnlyList<ScriptWarning> Warnings(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(stored);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return [.. document.RootElement.EnumerateArray()
                .Where(f => f.ValueKind == JsonValueKind.Object && Text(f, "severity") == "warning" && Text(f, "reason") is not null)
                .Select(f => new ScriptWarning(Text(f, "path"), Text(f, "claim"), Text(f, "reason")!))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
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
            .Where(StudioInputsSource.Intact)
            .GroupBy(a => a.PipelineRunId!.Value)
            .ToDictionary(g => g.Key, g => g.MaxBy(a => a.Version)!.Content);

        return new TopicHistory(
            run.StartedAt,
            [.. others.Select(o => new PriorTopic(o.Id, o.StartedAt, o.Status, o.CompletedAt, o.Outcome, current.GetValueOrDefault(o.Id)))]);
    }
}
