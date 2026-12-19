using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Api;

/// <summary>FR-611 (1.1.0): which gates belong to a run, for its gate list and its gate decisions.</summary>
public static class PipelineRunGates
{
    /// <summary>
    /// FR-611: the gates of <paramref name="run"/>: those linked to it, and for a run with a subject (a Build project's release
    /// version, §4.10) also its project's gates of that version that no run was linked to (rows written before runs were).
    /// </summary>
    public static IQueryable<ApprovalGate> OfRun(IQueryable<ApprovalGate> gates, PipelineRun run)
    {
        ArgumentNullException.ThrowIfNull(gates);
        ArgumentNullException.ThrowIfNull(run);
        var runId = run.Id;
        if (run.SubjectId is not { } subject)
        {
            return gates.Where(g => g.PipelineRunId == runId);
        }

        var projectId = run.ProjectId;
        return gates.Where(g => g.PipelineRunId == runId
            || (g.PipelineRunId == null && g.ProjectId == projectId && g.ReleaseVersionId == subject));
    }
}
