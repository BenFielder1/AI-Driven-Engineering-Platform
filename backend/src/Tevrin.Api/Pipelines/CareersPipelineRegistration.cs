using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Pack.Careers;

namespace Tevrin.Api.Pipelines;

/// <summary>
/// FR-378–FR-390: the job applications pack in the host. It registers the pack (its two definitions, schemas and prompts),
/// binds its guards and handlers by name, and implements what they read besides the engine's facts
/// (<see cref="CareersInputsSource"/>, <see cref="CareersPostingHistorySource"/>). The fact-checker's
/// <c>{{STAGE_ID}}</c> comes from <see cref="CareersStageContextProvider"/> (FR-385, D-0.9.0-13). Its agent stages run on
/// the generic agent stage job with the generic hooks (budget, token accounting, audit and redaction, D-0.8.0-7). Nothing
/// is external: the pack has no tools and no external handlers (FR-388).
/// </summary>
public static class CareersPipelineRegistration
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
public sealed class CareersInputsSource(IEngineDbContext db) : ICareersInputsSource
{
    private static readonly (string Stage, string Key)[] CheckedOutputs =
        [("tailor", CareersArtifacts.TailoredCv), ("letter", CareersArtifacts.CoverLetter)];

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

    public async Task<IReadOnlyList<FactCheckWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        if (run is null)
        {
            return [];
        }

        var warnings = new List<FactCheckWarning>();
        foreach (var (stage, key) in CheckedOutputs)
        {
            if (await CurrentAsync(db, run, key, cancellationToken) is not { AgentRunId: { } agentRunId })
            {
                continue;
            }

            var stored = await db.AgentRuns.AsNoTracking()
                .Where(r => r.Id == agentRunId && r.PipelineRunId == runId)
                .Select(r => r.ValidatorFindings)
                .FirstOrDefaultAsync(cancellationToken);
            warnings.AddRange(Warnings(stage, stored));
        }

        return warnings;
    }

    /// <summary>The run's newest current version of <paramref name="key"/> (its own, not a branch's or a map item's), or
    /// <c>null</c>.</summary>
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

    /// <summary>The <c>warning</c> findings of a run's stored validator findings (FR-350's
    /// <c>[{ agent, path?, claim?, reason, severity }]</c>), in the order stored.</summary>
    internal static IEnumerable<FactCheckWarning> Warnings(string stage, string? stored)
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
                .Select(f => new FactCheckWarning(stage, Text(f, "path"), Text(f, "claim"), Text(f, "reason")!))];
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
            .Where(CareersInputsSource.Intact)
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
