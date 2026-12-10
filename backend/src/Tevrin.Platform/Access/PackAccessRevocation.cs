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
/// FR-481, FR-482, §4.108, §4.109 (1.0.0, M102): ends apps' access when a pack is withdrawn or an app's owner can no longer
/// see its listing. Each affected <c>active</c> grant becomes <c>revoked</c> (<see cref="AppAccessRules.Next"/> with
/// <see cref="AccessEvent.Revoke"/>), its client loses <c>scp:pack:&lt;slug&gt;</c>, and an <c>APP_ACCESS_CHANGED</c>
/// event records it, all in the caller's transaction. The caller holds the pack row's lock; the apps are locked here in id
/// order (§4.109's lock order: pack, then apps).
/// </summary>
public sealed class PackAccessRevocation(TevrinDbContext db, IOpenIddictApplicationManager applications, TimeProvider time) : IPackAccessRevocation
{
    public async Task RevokeAllAsync(Guid packId, string scope, string actor, CancellationToken cancellationToken)
    {
        var appIds = await db.AppPackAccess.AsNoTracking()
            .Where(a => a.PackId == packId && a.State == AppPackAccessState.Active)
            .Select(a => a.AppId)
            .ToListAsync(cancellationToken);
        await RevokeAsync(packId, scope, appIds, AccessRevocationReasons.Withdrawn, actor, cancellationToken);
    }

    public async Task RevokeHiddenAsync(Guid packId, string scope, string reason, string actor, CancellationToken cancellationToken)
    {
        // The caller's pending change (a removed invite, an edited listing) is what the sight must be decided on.
        await db.SaveChangesAsync(cancellationToken);
        var pack = await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packId, cancellationToken);
        var listing = await db.PackListings.AsNoTracking().FirstOrDefaultAsync(l => l.PackId == packId, cancellationToken);
        if (pack is null || listing is null)
        {
            return;
        }

        var grants = await (
                from a in db.AppPackAccess.AsNoTracking()
                where a.PackId == packId && a.State == AppPackAccessState.Active
                join d in db.DeveloperApps.AsNoTracking() on a.AppId equals d.Id
                select new { a.AppId, d.OwnerUserId })
            .ToListAsync(cancellationToken);

        // §4.108 once per owner: a member, an admin, an invited verified address or a public listing still sees it.
        var hidden = new List<Guid>(grants.Count);
        foreach (var owner in grants.GroupBy(g => g.OwnerUserId))
        {
            var (_, sight) = await ListingSights.ForUserAsync(db, pack, listing, owner.Key, cancellationToken);
            if (sight == ListingSight.Hidden)
            {
                hidden.AddRange(owner.Select(g => g.AppId));
            }
        }

        await RevokeAsync(packId, scope, hidden, reason, actor, cancellationToken);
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
