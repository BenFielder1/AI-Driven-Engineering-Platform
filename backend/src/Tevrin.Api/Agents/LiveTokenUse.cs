using System.Collections.Concurrent;

namespace Tevrin.Api.Agents;

/// <summary>
/// FR-26, FR-636: the tokens of step conversations that are still going on. A run's tokens reach the project's count only when
/// it ends, so without this each of several steps would see the budget as if it ran alone.
/// </summary>
public sealed class LiveTokenUse
{
    private readonly ConcurrentDictionary<Guid, (Guid ProjectId, long Tokens)> _runs = new();

    /// <summary>Records what the run has used so far, and returns what the project's other running steps have.</summary>
    public long Report(Guid projectId, Guid runId, long tokens)
    {
        _runs[runId] = (projectId, tokens);
        return _runs.Where(r => r.Key != runId && r.Value.ProjectId == projectId).Sum(r => r.Value.Tokens);
    }

    /// <summary>The run is over: its tokens are in the project's count.</summary>
    public void Remove(Guid runId) => _runs.TryRemove(runId, out _);
}
