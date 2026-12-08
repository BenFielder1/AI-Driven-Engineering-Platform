using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;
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
/// <see cref="ListingVisibilityRules.See"/>, for browsing and the listing page alike (and for access requests, M102). The
/// database query only narrows the candidates (listed listings that are public, of a project the viewer is a member of, or
/// invited to their address, or every one for an admin), then the rule decides, and the search, filters and paging
/// (<see cref="MarketplaceSearch"/>) run over what it lets through. A listing the viewer may not see is 404.
/// </summary>
public sealed class Marketplace(TevrinDbContext db, PipelineRegistryHost registry)
{
    /// <summary>FR-485: the listed listings the viewer may see, searched, filtered and paged, in title order.</summary>
    public async Task<MarketplacePage> BrowseAsync(MarketplaceViewer viewer, MarketplaceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(query);
        var me = await AccountAsync(viewer.UserId, cancellationToken);
        // §4.108 compares the whole address case-insensitively: ILIKE with the LIKE wildcards escaped.
        var pattern = me.Email?.Trim() is { Length: > 0 } address ? EscapeLike(address) : null;
        var userId = viewer.UserId;
        var isAdmin = viewer.IsAdmin;
        var rows = await (
            from l in db.PackListings.AsNoTracking()
            join p in db.Packs.AsNoTracking() on l.PackId equals p.Id
            where l.Status == PackListingStatus.Listed && p.Slug != null
            select new
            {
                p.Id,
                p.Kind,
                Slug = p.Slug!,
                p.Title,
                l.Visibility,
                l.Status,
                l.Summary,
                l.Tags,
                Member = p.ProjectId != null && db.ProjectMembers.Any(m => m.ProjectId == p.ProjectId && m.UserId == userId),
                Invited = pattern != null && db.PackInvites.Any(i => i.PackId == p.Id && EF.Functions.ILike(i.Email, pattern, "\\")),
                Published = p.Kind == PackKind.Official || db.PackVersions.Any(v => v.PackId == p.Id && v.State == PackVersionState.Published),
            } into r
            where isAdmin || r.Visibility == PackListingVisibility.Public || r.Member || r.Invited
            select r)
            .ToListAsync(cancellationToken);

        var visible = rows
            .Select(r =>
            {
                var facts = Facts(r.Visibility, r.Status, r.Published);
                var sight = ListingVisibilityRules.See(facts, new ListingViewer(isAdmin, r.Member, me.Email, me.Verified), r.Invited && me.Email is { } email ? [email] : []);
                return (Row: r, Facts: facts, Sight: sight);
            })
            .Where(x => ListingVisibilityRules.InBrowse(x.Facts, x.Sight))
            .Where(x => MarketplaceSearch.Matches(
                new MarketplaceEntry(x.Row.Kind == PackKind.Official, x.Row.Visibility == PackListingVisibility.Public, x.Row.Title, x.Row.Summary, x.Row.Tags),
                query.Search,
                query.Filter,
                query.Tag))
            .OrderBy(x => x.Row.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Row.Slug, StringComparer.Ordinal)
            .ToList();

        var page = visible.Skip((int)Math.Min((long)(query.Page - 1) * query.Limit, int.MaxValue)).Take(query.Limit).ToList();
        var latest = await LatestAsync([.. page.Where(x => x.Row.Kind == PackKind.User).Select(x => x.Row.Id)], cancellationToken);
        var items = page.Select(x =>
        {
            var official = x.Row.Kind == PackKind.Official;
            var version = latest.GetValueOrDefault(x.Row.Id);
            return new MarketplaceItem(
                x.Row.Id,
                x.Row.Slug,
                x.Row.Title,
                x.Row.Summary,
                x.Row.Tags,
                official,
                x.Row.Visibility,
                official ? OfficialPackListings.Publisher : version?.Publisher,
                official ? ProductVersion.Current : version?.Version,
                x.Sight);
        }).ToList();
        return new MarketplacePage(items, query.Page, query.Limit, visible.Count);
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
        IReadOnlyList<string> invited = listing.Visibility == PackListingVisibility.Private
            ? await db.PackInvites.AsNoTracking().Where(i => i.PackId == pack.Id).Select(i => i.Email).ToListAsync(cancellationToken)
            : [];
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
