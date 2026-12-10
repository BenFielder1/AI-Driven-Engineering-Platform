using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Packs;

/// <summary>Who browses: the signed-in user and whether they are an admin (§4.108).</summary>
public sealed record MarketplaceViewer(Guid UserId, bool IsAdmin);

/// <summary>FR-485: a browse request: search text, filter and tag (each optional) and a 1-based page.</summary>
public sealed record MarketplaceQuery(string? Search, MarketplaceFilter? Filter, string? Tag, int Page, int Limit);

/// <summary>FR-485: a listing in the marketplace. <see cref="Publisher"/> is "Tevrin" for an official pack, else the
/// display name of whoever published the latest version (<c>null</c> once that account is deleted). <see cref="SeenAs"/>
/// is why the viewer may see it (§4.108).</summary>
public sealed record MarketplaceItem(
    Guid PackId,
    string Slug,
    string Title,
    string Summary,
    IReadOnlyList<string> Tags,
    bool Official,
    PackListingVisibility Visibility,
    string? Publisher,
    string? LatestVersion,
    ListingSight SeenAs);

/// <summary>FR-485: one page of the marketplace.</summary>
public sealed record MarketplacePage(IReadOnlyList<MarketplaceItem> Items, int Page, int Limit, int Total);

/// <summary>FR-479, FR-485: a version on the listing page, with its release notes.</summary>
public sealed record MarketplaceVersion(string Version, PackVersionState State, string? Notes, DateTimeOffset? PublishedAt);

/// <summary>FR-480, FR-485: a listing's page: the item, its description and status, what the latest version shows
/// (<see cref="Detail"/>) and its versions, highest first.</summary>
public sealed record MarketplaceDetail(
    MarketplaceItem Item,
    string Description,
    PackListingStatus Status,
    ListingDetail? Detail,
    IReadOnlyList<MarketplaceVersion> Versions);

/// <summary>
/// FR-485, §4.108 (1.0.0, M101): the marketplace. Who may see what is decided by one pure function,
/// <see cref="ListingVisibilityRules.See"/>, for browsing and the listing page alike (and, through the same rule, for access requests).
/// Browsing states the same rule, the search and the filters (<see cref="MarketplaceSearch"/>'s) in SQL so it pages and
/// counts there. A listing the viewer may not see is 404.
/// </summary>
public sealed class Marketplace(TevrinDbContext db, PipelineRegistryHost registry)
{
    /// <summary>
    /// FR-485: the listed listings the viewer may see, searched, filtered and paged, in title order then slug. Visibility
    /// (§4.108), the search, the tag, the filter, the order, the count and the page are all SQL (invites are citext, holding
    /// addresses normalised as <see cref="ListingVisibilityRules.NormalizeEmail"/> does), so <c>total</c> counts exactly the
    /// rows paged; the pure rule only says what each row is seen as.
    /// </summary>
    public async Task<MarketplacePage> BrowseAsync(MarketplaceViewer viewer, MarketplaceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(query);
        var me = await AccountAsync(viewer.UserId, cancellationToken);

        // §4.108: one normalisation; the invite column is citext, so SQL equality is case-insensitive too.
        var address = me.Verified && ListingVisibilityRules.NormalizeEmail(me.Email) is { Length: > 0 } normalized ? normalized : null;
        var userId = viewer.UserId;
        var isAdmin = viewer.IsAdmin;
        var rows =
            from l in db.PackListings.AsNoTracking()
            join p in db.Packs.AsNoTracking() on l.PackId equals p.Id
            where l.Status == PackListingStatus.Listed && p.Slug != null
            where p.Kind == PackKind.Official || db.PackVersions.Any(v => v.PackId == p.Id && v.State == PackVersionState.Published)
            let member = p.ProjectId != null && db.ProjectMembers.Any(m => m.ProjectId == p.ProjectId && m.UserId == userId)
            let invited = address != null && db.PackInvites.Any(i => i.PackId == p.Id && i.Email == address)
            where isAdmin || l.Visibility == PackListingVisibility.Public || member || invited
            select new { p.Id, p.Kind, Slug = p.Slug!, p.Title, l.Visibility, l.Status, l.Summary, l.Tags, Member = member, Invited = invited };

        rows = query.Filter switch
        {
            MarketplaceFilter.Official => rows.Where(r => r.Kind == PackKind.Official),
            MarketplaceFilter.Public => rows.Where(r => r.Kind == PackKind.User && r.Visibility == PackListingVisibility.Public),
            MarketplaceFilter.PrivateInvited => rows.Where(r => r.Visibility == PackListingVisibility.Private),
            _ => rows,
        };

        if (query.Tag?.Trim().ToLowerInvariant() is { Length: > 0 } tag)
        {
            var tagged = db.Database.SqlQuery<Guid>(
                $"""SELECT pack_id AS "Value" FROM pack_listings WHERE tags @> CAST({TevrinJson.Serialize(new[] { tag })} AS jsonb)""");
            rows = rows.Where(r => tagged.Contains(r.Id));
        }

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var like = $"%{EscapeLike(search)}%";
            var byTag = db.Database.SqlQuery<Guid>(
                $"""SELECT pack_id AS "Value" FROM pack_listings WHERE EXISTS (SELECT 1 FROM jsonb_array_elements_text(tags) AS t(value) WHERE t.value ILIKE {like} ESCAPE '\')""");
            rows = rows.Where(r => EF.Functions.ILike(r.Title, like, "\\") || EF.Functions.ILike(r.Summary, like, "\\") || byTag.Contains(r.Id));
        }

        var total = await rows.CountAsync(cancellationToken);
        var skip = (long)(query.Page - 1) * query.Limit;
        var page = skip >= total
            ? []
            : await rows.OrderBy(r => r.Title).ThenBy(r => r.Slug).Skip((int)skip).Take(query.Limit).ToListAsync(cancellationToken);

        // What the viewer sees each row as (§4.108). SQL already applied the rule, the search and the filters, so no row is
        // dropped here: the page and `total` agree. Whether the viewer is invited is SQL's citext answer, as on the
        // listing page (InvitedAs), so browse and detail never disagree.
        var latest = await LatestAsync([.. page.Where(r => r.Kind == PackKind.User).Select(r => r.Id)], cancellationToken);
        var items = new List<MarketplaceItem>(page.Count);
        foreach (var r in page)
        {
            var facts = Facts(r.Visibility, r.Status, published: true);
            var sight = ListingVisibilityRules.See(facts, new ListingViewer(isAdmin, r.Member, me.Email, me.Verified), InvitedAs(r.Invited, address));
            var official = r.Kind == PackKind.Official;
            var version = latest.GetValueOrDefault(r.Id);
            items.Add(new MarketplaceItem(
                r.Id,
                r.Slug,
                r.Title,
                r.Summary,
                r.Tags,
                official,
                r.Visibility,
                official ? OfficialPackListings.Publisher : version?.Publisher,
                official ? ProductVersion.Current : version?.Version,
                sight));
        }

        return new MarketplacePage(items, query.Page, query.Limit, total);
    }

    /// <summary>
    /// FR-480, FR-485: the listing page of <paramref name="slug"/>: listed or unlisted (an unlisted one by direct link
    /// only), with what the latest version shows and the versions with their notes. 404 <c>NOT_FOUND</c> when the viewer
    /// may not see it (§4.108), including a withdrawn or unpublished pack.
    /// </summary>
    public async Task<Result<MarketplaceDetail>> GetAsync(MarketplaceViewer viewer, string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var pack = await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug, cancellationToken);
        var listing = pack is null ? null : await db.PackListings.AsNoTracking().FirstOrDefaultAsync(l => l.PackId == pack.Id, cancellationToken);
        if (pack?.Slug is null || listing is null)
        {
            return Result.Failure<MarketplaceDetail>(NotFound());
        }

        var me = await AccountAsync(viewer.UserId, cancellationToken);
        var member = pack.ProjectId is { } projectId
            && await db.ProjectMembers.AsNoTracking().AnyAsync(m => m.ProjectId == projectId && m.UserId == viewer.UserId, cancellationToken);
        // §4.108: invited is the same citext equality browsing uses, on the same normalised verified address.
        var address = me.Verified && ListingVisibilityRules.NormalizeEmail(me.Email) is { Length: > 0 } normalized ? normalized : null;
        var isInvited = address is not null
            && listing.Visibility == PackListingVisibility.Private
            && await db.PackInvites.AsNoTracking().AnyAsync(i => i.PackId == pack.Id && i.Email == address, cancellationToken);
        var invited = InvitedAs(isInvited, address);
        var official = pack.Kind == PackKind.Official;
        IReadOnlyList<MarketplaceVersion> versions = official
            ? [new MarketplaceVersion(ProductVersion.Current, PackVersionState.Published, null, null)]
            : await VersionsAsync(pack.Id, cancellationToken);
        var facts = Facts(listing.Visibility, listing.Status, official || versions.Any(v => v.State == PackVersionState.Published));
        var sight = ListingVisibilityRules.See(facts, new ListingViewer(viewer.IsAdmin, member, me.Email, me.Verified), invited);
        if (sight == ListingSight.Hidden)
        {
            return Result.Failure<MarketplaceDetail>(NotFound());
        }

        string? publisher;
        string? latestVersion;
        ListingDetail? detail;
        if (official)
        {
            (publisher, latestVersion, detail) = (OfficialPackListings.Publisher, ProductVersion.Current, OfficialDetail(pack.Slug));
        }
        else
        {
            var view = await PackListings.ViewAsync(db, pack, cancellationToken);
            var latest = (await LatestAsync([pack.Id], cancellationToken)).GetValueOrDefault(pack.Id);
            (publisher, latestVersion, detail) = (latest?.Publisher, view.LatestVersion, view.Detail);
        }

        var item = new MarketplaceItem(pack.Id, pack.Slug, pack.Title, listing.Summary, listing.Tags, official, listing.Visibility, publisher, latestVersion, sight);
        return Result.Success(new MarketplaceDetail(item, listing.Description, listing.Status, detail, versions));
    }

    /// <summary>The invite list <see cref="ListingVisibilityRules.See"/> needs, given SQL's answer (citext equality on the
    /// normalised verified <paramref name="address"/>): that address when invited, else none.</summary>
    private static IReadOnlyList<string> InvitedAs(bool invited, string? address) => invited && address is not null ? [address] : [];

    private static ListingFacts Facts(PackListingVisibility visibility, PackListingStatus status, bool published) =>
        new(visibility == PackListingVisibility.Public, status == PackListingStatus.Listed, status == PackListingStatus.Withdrawn, published);

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    private static DomainError NotFound() => new(ErrorCodes.NotFound, "The pack was not found.");

    private async Task<(string? Email, bool Verified)> AccountAsync(Guid userId, CancellationToken cancellationToken)
    {
        var me = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.Email, u.EmailConfirmed }).FirstOrDefaultAsync(cancellationToken);
        return (me?.Email, me?.EmailConfirmed == true);
    }

    /// <summary>The latest published version of each user pack and who published it.</summary>
    private async Task<Dictionary<Guid, LatestVersion>> LatestAsync(IReadOnlyList<Guid> packIds, CancellationToken cancellationToken)
    {
        if (packIds.Count == 0)
        {
            return [];
        }

        var rows = await (
            from v in db.PackVersions.AsNoTracking()
            where packIds.Contains(v.PackId) && v.State == PackVersionState.Published && v.Version != null
            join u in db.Users.AsNoTracking() on v.PublishedBy equals (Guid?)u.Id into users
            from u in users.DefaultIfEmpty()
            select new { v.PackId, Version = v.Version!, Publisher = u == null ? null : u.Name })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.PackId).ToDictionary(g => g.Key, g =>
        {
            var top = g.MaxBy(r => PackVersionNumber.Parse(r.Version).Value)!;
            return new LatestVersion(top.Version, top.Publisher);
        });
    }

    /// <summary>FR-479: a user pack's published and withdrawn versions with their notes, highest first.</summary>
    private async Task<IReadOnlyList<MarketplaceVersion>> VersionsAsync(Guid packId, CancellationToken cancellationToken)
    {
        var rows = await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == packId && v.State != PackVersionState.Draft && v.Version != null)
            .Select(v => new MarketplaceVersion(v.Version!, v.State, v.Notes, v.PublishedAt))
            .ToListAsync(cancellationToken);
        return [.. rows.OrderByDescending(v => PackVersionNumber.Parse(v.Version).Value)];
    }

    /// <summary>
    /// FR-480, FR-484: what an official pack's listing shows, from its registered definitions and schemas (there is no
    /// snapshot: it ships with the product). Its pipelines keep their registered ids. Official packs reach market data
    /// only through the host's read-only adapters and declare no tools, so no host is listed. <c>null</c> when the
    /// registry failed to build.
    /// </summary>
    private ListingDetail? OfficialDetail(string slug)
    {
        if (registry.Registry is not { } loaded)
        {
            return null;
        }

        var schemas = loaded.Packs.FirstOrDefault(p => string.Equals(p.PackId, slug, StringComparison.Ordinal))?.Schemas
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var definitions = loaded.Definitions.Where(d => d.IsValid && string.Equals(d.PackId, slug, StringComparison.Ordinal)).Select(d => d.Definition!);
        var built = PackListingDetail.Build(slug, definitions, schemas, [], [], []);
        return built with { Pipelines = [.. built.Pipelines.Select(p => p with { Id = p.Key })] };
    }
}

/// <summary>A user pack's latest published version and the display name of who published it.</summary>
internal sealed record LatestVersion(string Version, string? Publisher);
