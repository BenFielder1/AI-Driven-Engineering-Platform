using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Activity;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Gates;

/// <summary>
/// FR-611 (1.1.0): the host's details of the engine's gate DTOs, so the run's gate routes show a Build project's gates
/// with everything 1.0.0's project gate route showed: every decided gate's decider name, and for a gate of a Build
/// project's run (the SDLC pipeline) the reason line, the escalation's cause and the blocked step (<see cref="GateReader"/>).
/// A gate recorded before runs were linked (no run, a release version) is a Build project's gate too. Queries: one for the
/// names, one for the runs, then <see cref="GateReader"/>'s fixed few for all the Build gates at once (the shared inbox's
/// page spans many projects).
/// </summary>
internal sealed class SdlcGateDetails(TevrinDbContext db, GateReader reader) : IGateDetailsSource
{
    public async Task<IReadOnlyDictionary<Guid, PipelineGateHostDetails>> DetailsAsync(IReadOnlyList<ApprovalGate> gates, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(gates);
        var names = await ActorResolver.NamesAsync(db, gates.Select(g => g.ReviewerId).OfType<Guid>(), cancellationToken);
        var result = gates.ToDictionary(
            g => g.Id,
            g => PipelineGateHostDetails.None with
            {
                DecidedByName = g.ReviewerId is { } reviewer ? names.GetValueOrDefault(reviewer, ActorResolver.DeletedUserName) : null,
            });

        var runIds = gates.Select(g => g.PipelineRunId).OfType<Guid>().Distinct().ToList();
        var sdlcRuns = runIds.Count == 0
            ? []
            : (await db.PipelineRuns.AsNoTracking()
                .Where(r => runIds.Contains(r.Id) && r.PipelineId == SdlcPack.PipelineId)
                .Select(r => r.Id)
                .ToListAsync(cancellationToken)).ToHashSet();
        List<ApprovalGate> build = [.. gates.Where(g => g.ReleaseVersionId is not null
            && (g.PipelineRunId is not { } run || sdlcRuns.Contains(run)))];
        foreach (var dto in await reader.ToDtosAsync(build, cancellationToken))
        {
            result[dto.Id] = result[dto.Id] with
            {
                Reason = dto.Reason,
                EscalationReason = dto.EscalationReason?.ToWire(),
                ExecutionStepId = dto.ExecutionStepId,
                StepNumber = dto.StepNumber,
            };
        }

        return result;
    }
}
