using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.Platform.Access;

/// <summary>§4.111 checks 4 and 6 for one (app, pack), read at request time: the grant's state (<c>null</c>: never granted)
/// and whether the pack is withdrawn.</summary>
public sealed record AppAccessStatus(AccessState? State, bool PackWithdrawn)
{
    /// <summary>The decision of <see cref="AppAccessRules.Consumer"/>.</summary>
    public ConsumerAccessDecision Decision => AppAccessRules.Consumer(State, PackWithdrawn);

    /// <summary>Whether the app may use the pack right now (an active grant and a pack that isn't withdrawn).</summary>
    public bool IsActive => Decision == ConsumerAccessDecision.Allowed;
}

/// <summary>
/// FR-487, FR-490, §4.111 (1.0.0): whether an app's access to a pack is in force right now, read from the database on
/// every call, so removal, blocking and revocation take effect on the next consumer API request rather than at token
/// expiry. The consumer API (M103) calls it after its token and app checks, and applies its scope check between
/// <see cref="ConsumerAccessDecision.NotFound"/> and <see cref="ConsumerAccessDecision.Revoked"/>.
/// </summary>
public interface IAppAccessReader
{
    Task<AppAccessStatus> GetAsync(Guid appId, Guid packId, CancellationToken cancellationToken);
}

/// <summary>The <see cref="IAppAccessReader"/> on the one database: one indexed read of the grant and the listing.</summary>
public sealed class AppAccessReader(TevrinDbContext db) : IAppAccessReader
{
    public async Task<AppAccessStatus> GetAsync(Guid appId, Guid packId, CancellationToken cancellationToken)
    {
        var row = await (
            from p in db.Packs.AsNoTracking()
            where p.Id == packId
            select new
            {
                State = db.AppPackAccess.Where(a => a.AppId == appId && a.PackId == packId).Select(a => (AppPackAccessState?)a.State).FirstOrDefault(),
                Withdrawn = db.PackListings.Any(l => l.PackId == packId && l.Status == PackListingStatus.Withdrawn),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? new AppAccessStatus(null, false) : new AppAccessStatus(row.State?.ToRules(), row.Withdrawn);
    }
}
