using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-611, FR-612 (1.1.0): reads across a project's runs, so a page asks once instead of once per run: the project's gates
/// of every run, and an agent run found by its id alone (its run and project read from the row).
/// </summary>
public sealed class PipelineProjectReads(IEngineDbContext db, PipelineRunReader runs, PipelineAgentRunReader agentRuns)
{
    /// <summary>The most gates one request returns (<c>limit</c> 1–500, default 200).</summary>
    public const int MaxGates = 500;

    public const int DefaultGates = 200;

    /// <summary>
    /// FR-611: the gates of every run of project <paramref name="projectId"/>, and its gates recorded before runs were
    /// linked (shown as the gate of their release version's run), newest first, at most <paramref name="limit"/>; only
    /// those with <paramref name="status"/> when given.
    /// </summary>
    public async Task<IReadOnlyList<PipelineGateDto>> GatesAsync(Guid projectId, GateStatus? status, int limit, CancellationToken cancellationToken)
    {
        var query = db.ApprovalGates.AsNoTracking().Where(g => g.ProjectId == projectId);
        if (status is { } wanted)
        {
            query = query.Where(g => g.Status == wanted);
        }

        var gates = await query.OrderByDescending(g => g.CreatedAt).ThenByDescending(g => g.Id).Take(limit).ToListAsync(cancellationToken);
        var subjects = gates.Where(g => g.PipelineRunId is null).Select(g => g.ReleaseVersionId).OfType<Guid>().Distinct().ToList();
        List<PipelineRun> owners = subjects.Count == 0
            ? []
            : await db.PipelineRuns.AsNoTracking()
                .Where(r => r.ProjectId == projectId && r.SubjectId != null && subjects.Contains(r.SubjectId.Value))
                .ToListAsync(cancellationToken);
        return await runs.ToGateDtosAsync(gates, owners, cancellationToken);
    }

    /// <summary>
    /// FR-612: the project and run of agent run <paramref name="agentRunId"/> (its run id, else the run of its project's
    /// release version for a row recorded before runs were linked); <c>null</c> when it doesn't exist or has no run.
    /// </summary>
    public async Task<(Guid ProjectId, PipelineRun Run)?> RunOfAgentRunAsync(Guid agentRunId, CancellationToken cancellationToken)
    {
        var row = await db.AgentRuns.AsNoTracking()
            .Where(r => r.Id == agentRunId)
            .Select(r => new { r.ProjectId, r.PipelineRunId, r.ReleaseVersionId })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var run = row.PipelineRunId is { } runId
            ? await db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken)
            : row.ReleaseVersionId is { } version
                ? await db.PipelineRuns.AsNoTracking().FirstOrDefaultAsync(r => r.ProjectId == row.ProjectId && r.SubjectId == version, cancellationToken)
                : null;
        return run is null ? null : (row.ProjectId, run);
    }

    /// <summary>FR-612: agent run <paramref name="agentRunId"/>'s detail in <paramref name="run"/>.</summary>
    public Task<PipelineAgentRunDetailDto?> AgentRunAsync(PipelineRun run, Guid agentRunId, CancellationToken cancellationToken) =>
        agentRuns.FindAsync(run, agentRunId, cancellationToken);
}
