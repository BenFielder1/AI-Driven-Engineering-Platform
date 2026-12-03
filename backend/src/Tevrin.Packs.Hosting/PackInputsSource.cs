using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Runs;

namespace Tevrin.Packs.Hosting;

/// <summary>
/// FR-433 (1.0.0): what the official packs' inputs sources share (FR-352): finding the run, the version of a key the run
/// pinned at its start, the run's newest current plain version of a key (no variant or map item; not superseded,
/// invalidated, rejected or corrupted, a failed integrity check counting as corrupted, FR-20), and the <c>warning</c>
/// findings stored on a validator's agent run (FR-350).
/// </summary>
public abstract class PackInputsSource(IEngineDbContext db)
{
    protected IEngineDbContext Db => db;

    /// <summary>The run <paramref name="runId"/>, untracked, or <c>null</c>.</summary>
    protected Task<PipelineRun?> FindRunAsync(Guid runId, CancellationToken cancellationToken) =>
        db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);

    /// <summary>The guard's run in the guard's project, untracked, or <c>null</c>.</summary>
    protected Task<PipelineRun?> FindRunAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == context.RunId && r.ProjectId == context.ProjectId, cancellationToken);
    }

    /// <summary>The intact version of <paramref name="key"/> the run pinned at its start, or <c>null</c>.</summary>
    protected async Task<Artifact?> PinnedAsync(PipelineRun run, string key, CancellationToken cancellationToken)
    {
        var pinned = await ProjectArtifacts.PinnedAsync(db, run, [key], cancellationToken);
        return pinned.FirstOrDefault(a => a.Type == key && Intact(a));
    }

    /// <summary>A key's content: the pinned version when the run pinned <paramref name="key"/>, otherwise the run's newest
    /// current plain version (<see cref="CurrentAsync"/>); <c>null</c> when there is none.</summary>
    protected async Task<string?> PinnedOrCurrentAsync(PipelineRun run, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        return run.PinnedArtifacts.ContainsKey(key)
            ? (await PinnedAsync(run, key, cancellationToken))?.Content
            : (await CurrentAsync(run, key, cancellationToken))?.Content;
    }

    /// <summary>The run's newest current plain version of <paramref name="key"/> (its own, not a branch's or a map item's),
    /// or <c>null</c>.</summary>
    protected async Task<Artifact?> CurrentAsync(PipelineRun run, string key, CancellationToken cancellationToken)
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

    /// <summary>The validator findings stored on the run's agent run <paramref name="agentRunId"/>, or <c>null</c>.</summary>
    protected Task<string?> StoredFindingsAsync(Guid agentRunId, Guid runId, CancellationToken cancellationToken) =>
        db.AgentRuns.AsNoTracking()
            .Where(r => r.Id == agentRunId && r.PipelineRunId == runId)
            .Select(r => r.ValidatorFindings)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Whether the artifact passes its integrity check (FR-20).</summary>
    internal static bool Intact(Artifact artifact) =>
        ArtifactRules.IntegrityOf(artifact.Status, artifact.Content, artifact.ContentHash) == ArtifactIntegrity.Ok;

    /// <summary>The <c>warning</c> findings of stored validator findings (FR-350's
    /// <c>[{ agent, path?, claim?, reason, severity }]</c>), in the order stored, each made by
    /// <paramref name="create"/>(path, claim, reason). Anything that isn't a JSON array gives none.</summary>
    protected static IReadOnlyList<T> Warnings<T>(string? stored, Func<string?, string?, string, T> create)
    {
        ArgumentNullException.ThrowIfNull(create);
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
                .Select(f => create(Text(f, "path"), Text(f, "claim"), Text(f, "reason")!))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
