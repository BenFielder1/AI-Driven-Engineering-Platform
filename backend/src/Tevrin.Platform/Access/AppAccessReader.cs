using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Access;

/// <summary>§4.111 checks 4 and 6 for one (app, pack), read at request time: the grant's state (<c>null</c>: never granted),
/// whether the pack is withdrawn, and whether the app's owner may still see the listing (§4.108).</summary>
public sealed record AppAccessStatus(AccessState? State, bool PackWithdrawn, bool OwnerSeesListing)
{
    /// <summary>The decision of <see cref="AppAccessRules.Consumer"/>.</summary>
    public ConsumerAccessDecision Decision => AppAccessRules.Consumer(State, PackWithdrawn, OwnerSeesListing);

    /// <summary>Whether the app may use the pack right now (an active grant, a pack that isn't withdrawn and a listing its
    /// owner sees).</summary>
    public bool IsActive => Decision == ConsumerAccessDecision.Allowed;
}

/// <summary>
/// FR-487, FR-490, §4.108, §4.111 (1.0.0): whether an app's access to a pack is in force right now, read from the database
/// on every call, so removal, blocking and revocation take effect on the next consumer API request rather than at token
/// expiry. As defence in depth it also checks that the app's owner may still see the listing (§4.108, the same function
/// as the marketplace), so a path that missed a revocation still refuses. The consumer API (M103) calls it after its token
/// and app checks, and applies its scope check between <see cref="ConsumerAccessDecision.NotFound"/> and
/// <see cref="ConsumerAccessDecision.Revoked"/>.
/// </summary>
public interface IAppAccessReader
{
    Task<AppAccessStatus> GetAsync(Guid appId, Guid packId, CancellationToken cancellationToken);
}

/// <summary>The <see cref="IAppAccessReader"/> on the one database: the grant, the listing and the owner's sight of it.</summary>
public sealed class AppAccessReader(TevrinDbContext db) : IAppAccessReader
{
    public async Task<AppAccessStatus> GetAsync(Guid appId, Guid packId, CancellationToken cancellationToken)
    {
        var grant = await (
            from a in db.AppPackAccess.AsNoTracking()
            where a.AppId == appId && a.PackId == packId
            join d in db.DeveloperApps.AsNoTracking() on a.AppId equals d.Id
            select new { a.State, d.OwnerUserId })
            .FirstOrDefaultAsync(cancellationToken);
        var pack = await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packId, cancellationToken);
        var listing = await db.PackListings.AsNoTracking().FirstOrDefaultAsync(l => l.PackId == packId, cancellationToken);
        if (grant is null || pack is null || listing is null)
        {
            return new AppAccessStatus(null, listing?.Status == PackListingStatus.Withdrawn, false);
        }

        var (_, sight) = await ListingSights.ForUserAsync(db, pack, listing, grant.OwnerUserId, cancellationToken);
        return new AppAccessStatus(grant.State.ToRules(), listing.Status == PackListingStatus.Withdrawn, sight != ListingSight.Hidden);
    }
}
