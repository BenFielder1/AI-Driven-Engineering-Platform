using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Access;

/// <summary>§4.111 checks 4 and 6 for one (app, pack), read at request time: the grant's state (<c>null</c>: never granted),
/// whether the pack is withdrawn, and whether the app's owner may still see the listing (§4.108).</summary>
public sealed record AppAccessStatus(AccessState? State, bool PackWithdrawn, bool OwnerSeesListing)
{
    /// <summary>No grant (or no such pack): §4.111 check 4's 404.</summary>
    public static AppAccessStatus None { get; } = new(null, false, false);

    /// <summary>The decision of <see cref="AppAccessRules.Consumer"/>.</summary>
    public ConsumerAccessDecision Decision => AppAccessRules.Consumer(State, PackWithdrawn, OwnerSeesListing);

    /// <summary>Whether the app may use the pack right now (an active grant, a pack that isn't withdrawn and a listing its
    /// owner sees).</summary>
    public bool IsActive => Decision == ConsumerAccessDecision.Allowed;
}

/// <summary>An app's access to the pack a consumer API route names by slug: the pack's id and its stored slug (both
/// <c>null</c> when no pack has that slug) and the status. <c>packs.slug</c> is citext, so a route may name the pack in
/// another case; the stored <see cref="Slug"/> is the canonical one the scope check uses (<c>pack:&lt;slug&gt;</c>).</summary>
public sealed record AppPackAccessStatus(Guid? PackId, AppAccessStatus Status, string? Slug = null);

/// <summary>
/// FR-487, FR-490, §4.108, §4.111 (1.0.0): whether an app's access to a pack is in force right now, read from the database
/// on every call, so removal, blocking and revocation take effect on the next consumer API request rather than at token
/// expiry. As defence in depth it also checks that the app's owner may still see the listing (§4.108, the same function
/// as the marketplace), so a path that missed a revocation still refuses. The consumer API calls it after its token
/// and app checks, and applies its scope check between <see cref="ConsumerAccessDecision.NotFound"/> and
/// <see cref="ConsumerAccessDecision.Revoked"/> (<see cref="ConsumerAuthorization.Decide"/>).
/// </summary>
public interface IAppAccessReader
{
    Task<AppAccessStatus> GetAsync(Guid appId, Guid packId, CancellationToken cancellationToken);

    /// <summary>The same check for the pack whose slug is <paramref name="slug"/> (a consumer API route).</summary>
    Task<AppPackAccessStatus> GetAsync(Guid appId, string slug, CancellationToken cancellationToken);
}

/// <summary>
/// The <see cref="IAppAccessReader"/> on the one database: the grant, the listing and the owner's sight of it, in one query
/// (grant, pack, listing, whether a version is published, the owner's account and membership), plus a second one for the
/// invite only when the listing is private and nothing else lets the owner see it. Every request of the consumer API
/// pays this, so it stays at two round trips at most (M102 review).
/// </summary>
public sealed class AppAccessReader(TevrinDbContext db) : IAppAccessReader
{
    public async Task<AppAccessStatus> GetAsync(Guid appId, Guid packId, CancellationToken cancellationToken) =>
        (await ReadAsync(appId, db.Packs.AsNoTracking().Where(p => p.Id == packId), cancellationToken)).Status;

    public async Task<AppPackAccessStatus> GetAsync(Guid appId, string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slug);
        return await ReadAsync(appId, db.Packs.AsNoTracking().Where(p => p.Slug == slug), cancellationToken);
    }

    private async Task<AppPackAccessStatus> ReadAsync(Guid appId, IQueryable<PackRecord> packs, CancellationToken cancellationToken)
    {
        var row = await (
            from p in packs
            from d in db.DeveloperApps.AsNoTracking().Where(d => d.Id == appId)
            join l in db.PackListings.AsNoTracking() on p.Id equals l.PackId into listings
            from l in listings.DefaultIfEmpty()
            join u in db.Users.AsNoTracking() on d.OwnerUserId equals u.Id into owners
            from u in owners.DefaultIfEmpty()
            select new
            {
                PackId = p.Id,
                p.Slug,
                Grant = db.AppPackAccess.Where(a => a.AppId == d.Id && a.PackId == p.Id).Select(a => (AppPackAccessState?)a.State).FirstOrDefault(),
                HasListing = l != null,
                Visibility = l == null ? PackListingVisibility.Private : l.Visibility,
                Status = l == null ? PackListingStatus.Withdrawn : l.Status,
                Published = p.Kind == PackKind.Official
                    || db.PackVersions.Any(v => v.PackId == p.Id && v.State == PackVersionState.Published),
                HasOwner = u != null,
                Email = u == null ? null : u.Email,
                EmailConfirmed = u != null && u.EmailConfirmed,
                IsAdmin = u != null && u.SystemRole == SystemRole.Admin,
                Member = p.ProjectId != null && db.ProjectMembers.Any(m => m.ProjectId == p.ProjectId && m.UserId == d.OwnerUserId),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return new AppPackAccessStatus(null, AppAccessStatus.None);
        }

        // No grant, or no listing (as before M103: both are check 4's 404).
        if (row.Grant is not { } grant || !row.HasListing)
        {
            return new AppPackAccessStatus(row.PackId, AppAccessStatus.None, row.Slug);
        }

        var withdrawn = row.Status == PackListingStatus.Withdrawn;
        if (!row.HasOwner)
        {
            return new AppPackAccessStatus(row.PackId, new AppAccessStatus(grant.ToRules(), withdrawn, false), row.Slug);
        }

        // §4.108, decided by the one pure function. The invite is read only when it could change the answer, with the same
        // normalised, verified address and citext equality as the marketplace.
        var facts = new ListingFacts(
            row.Visibility == PackListingVisibility.Public, row.Status == PackListingStatus.Listed, withdrawn, row.Published);
        var viewer = new ListingViewer(row.IsAdmin, row.Member, row.Email, row.EmailConfirmed);
        var sight = ListingVisibilityRules.See(facts, viewer, []);
        var address = row.EmailConfirmed && ListingVisibilityRules.NormalizeEmail(row.Email) is { Length: > 0 } normalized ? normalized : null;
        if (sight == ListingSight.Hidden
            && address is not null
            && !facts.IsPublic && !facts.IsWithdrawn && facts.IsPublished
            && await db.PackInvites.AsNoTracking().AnyAsync(i => i.PackId == row.PackId && i.Email == address, cancellationToken))
        {
            sight = ListingVisibilityRules.See(facts, viewer, [address]);
        }

        return new AppPackAccessStatus(row.PackId, new AppAccessStatus(grant.ToRules(), withdrawn, sight != ListingSight.Hidden), row.Slug);
    }
}
