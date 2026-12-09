using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-302: gates across every project the caller can see (filtered in SQL through
/// <see cref="IRunAccessPolicy.VisibleProjectIdsAsync"/>, §8), newest first, keyset-paged on (created, id), filterable by
/// status, pipeline and gate type.
/// </summary>
public sealed class PipelineGateInbox(
    IEngineDbContext db,
    IRunAccessPolicy access,
    IGateDecisionService decisions,
    PipelineRunReader runs,
    PipelineDefinitionResolver definitions)
{
    public async Task<PipelineGateInboxPageDto> PageAsync(
        GateStatus status, string? pipelineId, string? gateType, TimelineKey? cursor, int limit, CancellationToken cancellationToken)
    {
        var visible = await access.VisibleProjectIdsAsync(cancellationToken);
        var query = db.ApprovalGates.AsNoTracking()
            .Where(g => g.PipelineRunId != null && g.Status == status && visible.Contains(g.ProjectId));
        if (pipelineId is not null)
        {
            query = query.Where(g => db.PipelineRuns.Any(r => r.Id == g.PipelineRunId && r.PipelineId == pipelineId));
        }

        if (gateType is not null)
        {
            query = query.Where(g => g.Type == gateType);
        }

        var candidates = cursor is { } c
            ? [.. await query.Where(g => g.CreatedAt == c.At).ToListAsync(cancellationToken),
                .. await query.Where(g => g.CreatedAt < c.At).OrderByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id).Take(limit + 1).ToListAsync(cancellationToken)]
            : await query.OrderByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id).Take(limit + 1).ToListAsync(cancellationToken);

        // Newest first is the reverse of the timeline order; the cursor is the last item's (created, id).
        var ordered = candidates
            .Select(g => (Key: new TimelineKey(g.CreatedAt, PipelineTimelineKind.GateCreated, g.Id), Gate: g))
            .Where(x => cursor is not { } after || x.Key < after)
            .OrderByDescending(x => x.Key)
            .ToList();
        var page = ordered.Take(limit).ToList();
        var gates = await runs.ToGateDtosAsync([.. page.Select(x => x.Gate)], cancellationToken);

        // FR-500, §8: a gate in an app workspace whose pack the caller didn't publish loses the pack's content.
        var gateProjects = gates.Select(g => g.ProjectId).Distinct().ToList();
        HashSet<Guid> readable = gateProjects.Count == 0
            ? []
            : (await (await access.WithReadablePackContentAsync(visible.Where(id => gateProjects.Contains(id)), cancellationToken))
                .ToListAsync(cancellationToken)).ToHashSet();
        gates = [.. gates.Select(g => readable.Contains(g.ProjectId) ? g : PackContentRedaction.Gate(g))];

        var runIds = gates.Select(g => g.RunId).Distinct().ToList();
        var pipelines = await db.PipelineRuns.AsNoTracking()
            .Where(r => runIds.Contains(r.Id))
            .Select(r => new { r.Id, r.PipelineId, r.DefinitionHash })
            .ToListAsync(cancellationToken);
        var titles = new Dictionary<Guid, (string Id, string Title)>();
        foreach (var run in pipelines)
        {
            var title = (await definitions.ResolveAsync(run.DefinitionHash, cancellationToken))?.Definition.Title ?? run.PipelineId;
            titles[run.Id] = (run.PipelineId, title);
        }

        var projectIds = gates.Select(g => g.ProjectId).Distinct().ToList();
        var projects = projectIds.Count == 0 ? new Dictionary<Guid, InboxProject>() : await access.ProjectLabelsAsync(projectIds, cancellationToken);
        var decidable = projectIds.Count == 0 ? new HashSet<Guid>() : await decisions.DecidableProjectsAsync(projectIds, cancellationToken);
        var items = gates.Select(g => ToItem(g, projects, titles, decidable)).ToList();
        var next = ordered.Count > limit ? RunTimeline.Encode(page[^1].Key) : null;
        return new PipelineGateInboxPageDto(items, next);
    }

    /// <summary>An inbox item: the gate with its project name and kind (FR-448; an unknown project reads as an unnamed
    /// SDLC project), pipeline id and title, and whether the caller may decide it (its project is in
    /// <paramref name="decidable"/>; escalation gates follow the same rule).</summary>
    public static PipelineGateInboxItemDto ToItem(
        PipelineGateDto gate,
        IReadOnlyDictionary<Guid, InboxProject> projects,
        IReadOnlyDictionary<Guid, (string Id, string Title)> pipelines,
        IReadOnlySet<Guid> decidable)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(decidable);
        (string Id, string Title) pipeline = pipelines.TryGetValue(gate.RunId, out var p) ? p : (string.Empty, string.Empty);
        var project = projects.GetValueOrDefault(gate.ProjectId);
        return new PipelineGateInboxItemDto(
            gate, project?.Name ?? string.Empty, project?.Kind ?? ProjectKind.Sdlc, pipeline.Id, pipeline.Title, decidable.Contains(gate.ProjectId));
    }
}
