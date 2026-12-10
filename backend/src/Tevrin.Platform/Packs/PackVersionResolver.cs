using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Packs;

/// <summary>The stored version a new run pins: its id and number.</summary>
public sealed record ResolvedPackVersion(Guid Id, string Version);

/// <summary>
/// FR-481 (1.0.0): the run-start check where a version is chosen (an app's run, M103): the requested published version,
/// or the latest one, of a pack that isn't withdrawn; otherwise 409 <c>PACK_VERSION_UNAVAILABLE</c>
/// (<see cref="PackVersionAvailability"/>). Draft runs in the publisher's own project don't go through here.
/// </summary>
public sealed class PackVersionResolver(TevrinDbContext db)
{
    public async Task<Result<ResolvedPackVersion>> ResolveAsync(Guid packId, string? version, CancellationToken cancellationToken)
    {
        var withdrawn = await db.PackListings.AsNoTracking()
            .AnyAsync(l => l.PackId == packId && l.Status == PackListingStatus.Withdrawn, cancellationToken);
        var versions = await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == packId && v.State != PackVersionState.Draft)
            .Select(v => new { v.Id, Version = v.Version!, v.State })
            .ToListAsync(cancellationToken);
        var chosen = PackVersionAvailability.Choose(
            withdrawn, [.. versions.Select(v => new PackVersionCandidate(v.Version, v.State == PackVersionState.Withdrawn))], version);
        return chosen.IsFailure
            ? Result.Failure<ResolvedPackVersion>(chosen.Error!)
            : Result.Success(new ResolvedPackVersion(versions.First(v => v.Version == chosen.Value).Id, chosen.Value));
    }
}
