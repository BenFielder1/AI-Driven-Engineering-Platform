using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Access;

/// <summary>§4.109: the stored state (<see cref="AppPackAccessState"/>) and the rules' state (<see cref="AccessState"/>)
/// name the same four values.</summary>
public static class AccessStates
{
    public static AccessState ToRules(this AppPackAccessState state) => state switch
    {
        AppPackAccessState.Active => AccessState.Active,
        AppPackAccessState.Removed => AccessState.Removed,
        AppPackAccessState.Blocked => AccessState.Blocked,
        AppPackAccessState.Revoked => AccessState.Revoked,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static AppPackAccessState ToStored(this AccessState state) => state switch
    {
        AccessState.Active => AppPackAccessState.Active,
        AccessState.Removed => AppPackAccessState.Removed,
        AccessState.Blocked => AppPackAccessState.Blocked,
        AccessState.Revoked => AppPackAccessState.Revoked,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}

/// <summary>
/// §4.109: adds or removes an app's client permission <c>scp:pack:&lt;slug&gt;</c> through OpenIddict's manager. Its store
/// saves the context, so the grant change and its audit event pending in the same unit of work are written with it, in the
/// caller's transaction. The caller holds the app row's lock, so two changes to one client never race on its concurrency
/// token. The auth host reads the client per request, so a change takes effect at <c>/connect/token</c> at once.
/// </summary>
internal static class ClientScopePermissions
{
    /// <summary>Gives (<paramref name="granted"/>) or takes the permission for <paramref name="scope"/>; nothing when the
    /// client already agrees or no longer exists.</summary>
    public static async Task SetAsync(IOpenIddictApplicationManager applications, string clientId, string scope, bool granted, CancellationToken cancellationToken)
    {
        if (await applications.FindByClientIdAsync(clientId, cancellationToken) is not { } client)
        {
            return;
        }

        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, client, cancellationToken);
        var permission = ScopeRequestRules.ScopePermission(scope);
        var changed = granted ? descriptor.Permissions.Add(permission) : descriptor.Permissions.Remove(permission);
        if (changed)
        {
            // The descriptor carries the stored secret hash unchanged, so the secret isn't touched.
            await applications.UpdateAsync(client, descriptor, cancellationToken);
        }
    }
}

/// <summary>Row locks, always taken pack first, then apps in id order, so access changes, withdrawals and invite removals
/// never deadlock.</summary>
internal static class AccessLocks
{
    /// <summary>Holds the pack still against a withdrawal or an invite removal (they lock it for update).</summary>
    public static Task<int> SharePackAsync(TevrinDbContext db, Guid packId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT id FROM packs WHERE id = {packId} FOR SHARE", cancellationToken);

    /// <summary>Serialises the changes to one app's grants and client permissions.</summary>
    public static Task<int> AppsAsync(TevrinDbContext db, IReadOnlyCollection<Guid> appIds, CancellationToken cancellationToken)
    {
        var ids = appIds.Distinct().Order().ToArray();
        return ids.Length == 0
            ? Task.FromResult(0)
            : db.Database.ExecuteSqlAsync($"SELECT id FROM developer_apps WHERE id = ANY({ids}) ORDER BY id FOR UPDATE", cancellationToken);
    }
}

/// <summary>
/// §4.108 for one account on one pack: the listing's facts and why the account may see it, decided by
/// <see cref="ListingVisibilityRules.See"/> (as the marketplace's listing page does). Admin is the account's own system
/// role; <c>ignoreInvites</c> answers as if the account weren't invited (an invite removal in progress).
/// </summary>
internal static class ListingSights
{
    public static async Task<(ListingFacts Facts, ListingSight Sight)> ForUserAsync(
        TevrinDbContext db, PackRecord pack, PackListing listing, Guid userId, bool ignoreInvites, CancellationToken cancellationToken)
    {
        var published = pack.Kind == PackKind.Official
            || await db.PackVersions.AsNoTracking().AnyAsync(v => v.PackId == pack.Id && v.State == PackVersionState.Published, cancellationToken);
        var facts = new ListingFacts(
            listing.Visibility == PackListingVisibility.Public,
            listing.Status == PackListingStatus.Listed,
            listing.Status == PackListingStatus.Withdrawn,
            published);
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Email, u.EmailConfirmed, u.SystemRole })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return (facts, ListingSight.Hidden);
        }

        var member = pack.ProjectId is { } projectId
            && await db.ProjectMembers.AsNoTracking().AnyAsync(m => m.ProjectId == projectId && m.UserId == userId, cancellationToken);

        // §4.108: the same normalised, verified address and citext equality the marketplace uses.
        var address = user.EmailConfirmed && ListingVisibilityRules.NormalizeEmail(user.Email) is { Length: > 0 } normalized ? normalized : null;
        var invited = !ignoreInvites
            && address is not null
            && listing.Visibility == PackListingVisibility.Private
            && await db.PackInvites.AsNoTracking().AnyAsync(i => i.PackId == pack.Id && i.Email == address, cancellationToken);
        var viewer = new ListingViewer(user.SystemRole == SystemRole.Admin, member, user.Email, user.EmailConfirmed);
        return (facts, ListingVisibilityRules.See(facts, viewer, invited ? [address!] : []));
    }
}
