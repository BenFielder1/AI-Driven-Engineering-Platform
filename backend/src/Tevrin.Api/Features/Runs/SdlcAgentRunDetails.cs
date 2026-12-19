using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Runs;

/// <summary>
/// FR-612 (1.1.0): the host's details of the engine's agent run DTOs, so the run's agent-run routes show what 1.0.0's
/// <c>/api/projects/{id}/runs</c> showed (FR-23): the checkpoint each run ran at, the LLM connection that paid for it
/// (FR-79) and the 0.2.0 agent key of its step (§4.23). Four queries for any number of runs.
/// </summary>
internal sealed class SdlcAgentRunDetails(TevrinDbContext db) : IAgentRunDetailsSource
{
    public async Task<IReadOnlyDictionary<Guid, AgentRunHostDetails>> DetailsAsync(IReadOnlyList<AgentRun> runs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var checkpoints = await CheckpointsAsync(db, [.. runs.Select(r => r.Id)], cancellationToken);
        var labels = await CredentialLabelsAsync(db, [.. runs.Select(r => r.CredentialId).OfType<Guid>()], cancellationToken);
        var legacy = await LegacyAgentKeysAsync(db, [.. runs.Select(r => r.StepId).OfType<Guid>()], cancellationToken);
        return runs.ToDictionary(
            r => r.Id,
            r => new AgentRunHostDetails(
                checkpoints.GetValueOrDefault(r.Id),
                r.CredentialId is { } credential ? labels.GetValueOrDefault(credential) : null,
                r.StepId is { } step ? legacy.GetValueOrDefault(step) : null));
    }

    /// <summary>
    /// The checkpoint each run ran at, derived on read (no column): that of the artifact the run produced, else of the
    /// compliance report it wrote. Runs that produced neither (e.g. Code Generator step runs; steps carry no checkpoint)
    /// are left out and read as <c>null</c>. Two queries for any number of runs.
    /// </summary>
    public static async Task<Dictionary<Guid, int?>> CheckpointsAsync(TevrinDbContext db, IReadOnlyList<Guid> runIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(runIds);
        if (runIds.Count == 0)
        {
            return [];
        }

        var fromArtifacts = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.AgentRunId != null && runIds.Contains(a.AgentRunId.Value))
            .GroupBy(a => a.AgentRunId!.Value)
            .Select(g => new { RunId = g.Key, Checkpoint = g.Min(a => a.CheckpointAtCreation) })
            .ToListAsync(cancellationToken);
        var fromReports = await db.ComplianceReports.AsNoTracking()
            .Where(r => runIds.Contains(r.AgentRunId))
            .GroupBy(r => r.AgentRunId)
            .Select(g => new { RunId = g.Key, Checkpoint = g.Min(r => r.Checkpoint) })
            .ToListAsync(cancellationToken);
        var result = fromReports.ToDictionary(x => x.RunId, x => (int?)x.Checkpoint);
        foreach (var produced in fromArtifacts)
        {
            result[produced.RunId] = produced.Checkpoint;
        }

        return result;
    }

    /// <summary>
    /// FR-79: the display name (<c>Label (••••a1b2)</c>) of the connections that paid for runs. A deleted connection has
    /// none (its runs' <c>credential_id</c> is set null). Never the key.
    /// </summary>
    public static async Task<Dictionary<Guid, string>> CredentialLabelsAsync(TevrinDbContext db, IReadOnlyList<Guid> credentialIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(credentialIds);
        if (credentialIds.Count == 0)
        {
            return [];
        }

        var ids = credentialIds.Distinct().ToList();
        var rows = await db.LlmCredentials.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Label, c.Last4 })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(c => c.Id, c => LlmConnectionRules.DisplayName(c.Label, c.Last4));
    }

    /// <summary>
    /// §4.23, FR-129: the 0.2.0 agent key each step was planned with (<c>legacy_agent_key</c>), for the runs of those steps
    /// (derived on read, no run column). Steps without one are left out.
    /// </summary>
    public static async Task<Dictionary<Guid, string>> LegacyAgentKeysAsync(TevrinDbContext db, IReadOnlyList<Guid> stepIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(stepIds);
        if (stepIds.Count == 0)
        {
            return [];
        }

        var ids = stepIds.Distinct().ToList();
        var rows = await db.ExecutionSteps.AsNoTracking()
            .Where(s => ids.Contains(s.Id) && s.LegacyAgentKey != null)
            .Select(s => new { s.Id, s.LegacyAgentKey })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(s => s.Id, s => s.LegacyAgentKey!);
    }
}
