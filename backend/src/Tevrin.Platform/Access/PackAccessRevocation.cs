using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Access;

/// <summary>
/// FR-481, FR-482, §4.109 (1.0.0, M102): ends apps' access when a pack is withdrawn or an address leaves its invite list.
/// Each affected <c>active</c> grant becomes <c>revoked</c> (<see cref="AppAccessRules.Next"/> with
/// <see cref="AccessEvent.Revoke"/>), its client loses <c>scp:pack:&lt;slug&gt;</c>, and an <c>APP_ACCESS_CHANGED</c>
/// event records it, all in the caller's transaction. The caller holds the pack row's lock; the apps are locked here in id
/// order (§4.109's lock order: pack, then apps).
/// </summary>
public sealed class PackAccessRevocation(TevrinDbContext db, IOpenIddictApplicationManager applications, TimeProvider time) : IPackAccessRevocation
{
    /// <summary><c>reason</c> of a revocation by a withdrawal.</summary>
    public const string Withdrawn = "withdrawn";

    /// <summary><c>reason</c> of a revocation by an invite removal.</summary>
    public const string Uninvited = "uninvited";

    public async Task RevokeAllAsync(Guid packId, string scope, string actor, CancellationToken cancellationToken)
    {
        var appIds = await db.AppPackAccess.AsNoTracking()
            .Where(a => a.PackId == packId && a.State == AppPackAccessState.Active)
            .Select(a => a.AppId)
            .ToListAsync(cancellationToken);
        await RevokeAsync(packId, scope, appIds, Withdrawn, actor, cancellationToken);
    }

    public async Task RevokeUninvitedAsync(Guid packId, string scope, string email, string actor, CancellationToken cancellationToken)
    {
        var pack = await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packId, cancellationToken);
        var listing = await db.PackListings.AsNoTracking().FirstOrDefaultAsync(l => l.PackId == packId, cancellationToken);
        if (pack is null || listing is null)
        {
            return;
        }

        // The active grants of apps whose owner's verified email is the removed address (§4.108's comparison, in memory).
        var candidates = (await (
                from a in db.AppPackAccess.AsNoTracking()
                where a.PackId == packId && a.State == AppPackAccessState.Active
                join d in db.DeveloperApps.AsNoTracking() on a.AppId equals d.Id
                join u in db.Users.AsNoTracking() on d.OwnerUserId equals u.Id
                where u.EmailConfirmed
                select new { a.AppId, d.OwnerUserId, u.Email })
                .ToListAsync(cancellationToken))
            .Where(c => ListingVisibilityRules.EmailMatches(c.Email, email))
            .ToList();

        // Revoked only when the owner may no longer see the listing: a member, an admin, or a public listing still sees it.
        var revoked = new List<Guid>(candidates.Count);
        foreach (var candidate in candidates)
        {
            var (_, sight) = await ListingSights.ForUserAsync(db, pack, listing, candidate.OwnerUserId, ignoreInvites: true, cancellationToken);
            if (sight == ListingSight.Hidden)
            {
                revoked.Add(candidate.AppId);
            }
        }

        await RevokeAsync(packId, scope, revoked, Uninvited, actor, cancellationToken);
    }

    private async Task RevokeAsync(Guid packId, string scope, List<Guid> appIds, string reason, string actor, CancellationToken cancellationToken)
    {
        if (appIds.Count == 0)
        {
            return;
        }

        await AccessLocks.AppsAsync(db, appIds, cancellationToken);
        var pack = await db.Packs.AsNoTracking().SingleAsync(p => p.Id == packId, cancellationToken);
        var grants = await db.AppPackAccess
            .Where(a => a.PackId == packId && appIds.Contains(a.AppId) && a.State == AppPackAccessState.Active)
            .ToListAsync(cancellationToken);
        var apps = await db.DeveloperApps.AsNoTracking().Where(d => appIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, cancellationToken);
        var now = time.GetUtcNow();
        foreach (var grant in grants.OrderBy(g => g.AppId))
        {
            var next = AppAccessRules.Next(grant.State.ToRules(), AccessEvent.Revoke);
            if (next.Kind != AccessTransitionKind.Changed)
            {
                continue;
            }

            grant.State = next.To!.Value.ToStored();
            grant.ChangedAt = now;
            grant.ChangedBy = actor;
            var app = apps[grant.AppId];
            db.AddHostEvent(EventTypes.AppAccessChanged, AppAccess.Payload(app, pack, "revoked", reason), actor, now);
            await ClientScopePermissions.SetAsync(applications, app.ClientId, scope, granted: false, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
