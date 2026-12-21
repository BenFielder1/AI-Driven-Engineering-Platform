using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Packs;

/// <summary>
/// FR-480, FR-484 (1.0.0, M101): a pack's listing. Its Owner edits the visibility, summary, description, tags and
/// listed/unlisted status (<see cref="PackListingRules"/>); everything else it shows is derived from the latest published
/// version (<see cref="PackListingDetail"/>). An admin lists or unlists an official pack per instance. Who may see a
/// listing (§4.108) and browsing are M101b. Turning a listing private revokes the access of every app whose owner no
/// longer sees it (§4.108, <see cref="IPackAccessRevocation.RevokeHiddenAsync"/>), in the edit's transaction.
/// </summary>
public sealed class PackListings(TevrinDbContext db, IPackAccessRevocation revocation, TimeProvider time)
{
    /// <summary>FR-480: the project's pack's listing (the defaults when it has none yet) with its derived detail.</summary>
    public async Task<Result<PackListingView>> GetAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await UserPackOf.FindAsync(db, projectId, publishing: true, cancellationToken);
        return pack.IsFailure ? Result.Failure<PackListingView>(pack.Error!) : Result.Success(await ViewAsync(db, pack.Value, cancellationToken));
    }

    /// <summary>
    /// FR-480: an Owner's edit (creating the listing when the pack has none yet). 400 <c>VALIDATION</c> listing every
    /// problem (and for <c>status: withdrawn</c>); 409 <c>CONFLICT</c> when the listing is withdrawn or the sent version is
    /// stale. Public to private revokes the active grants of apps whose owner no longer sees the listing (§4.108);
    /// unlisting keeps existing access (FR-480).
    /// </summary>
    public async Task<Result<PackListingView>> UpdateAsync(Guid projectId, PackListingEdit edit, PackActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(actor);
        var text = PackListingRules.Validate(edit.Summary, edit.Description, edit.Tags, edit.Status == PackListingStatus.Withdrawn);
        if (text.IsFailure)
        {
            return Result.Failure<PackListingView>(text.Error!);
        }

        var found = await UserPackOf.FindAsync(db, projectId, publishing: true, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<PackListingView>(found.Error!);
        }

        var pack = found.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT id FROM packs WHERE id = {pack.Id} FOR UPDATE", cancellationToken);
        var listing = await db.PackListings.FirstOrDefaultAsync(l => l.PackId == pack.Id, cancellationToken);
        if (listing is null)
        {
            listing = db.PackListings.Add(new PackListing { PackId = pack.Id }).Entity;
        }
        else
        {
            if (PackListingRules.CheckEditable(listing.Status == PackListingStatus.Withdrawn) is { } withdrawn)
            {
                return Result.Failure<PackListingView>(withdrawn);
            }

            if (edit.RowVersion is { } expected)
            {
                db.Entry(listing).Property(l => l.RowVersion).OriginalValue = expected;
            }
        }

        var now = time.GetUtcNow();
        var madePrivate = listing.Visibility == PackListingVisibility.Public && edit.Visibility == PackListingVisibility.Private;
        listing.Visibility = edit.Visibility;
        listing.Status = edit.Status;
        listing.Summary = text.Value.Summary;
        listing.Description = text.Value.Description;
        listing.Tags = text.Value.Tags;
        listing.UpdatedAt = now;
        db.AddEvent(
            EventTypes.PackListingChanged,
            projectId,
            new { packId = pack.Id, slug = pack.Slug, visibility = listing.Visibility.ToWire(), status = listing.Status.ToWire(), tags = listing.Tags },
            actor.Actor,
            now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<PackListingView>(new DomainError(ErrorCodes.Conflict, "Someone else changed this listing first. Reload and try again."));
        }

        if (madePrivate && pack.Slug is not null)
        {
            await revocation.RevokeHiddenAsync(pack.Id, ScopeRequestRules.PackScope(pack.Slug), AccessRevocationReasons.MadePrivate, actor.Actor, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(await ViewAsync(db, pack, cancellationToken));
    }

    /// <summary>FR-484: the official packs' listings, in title order, published by Tevrin at the product version.</summary>
    public async Task<IReadOnlyList<OfficialPackListingView>> ListOfficialAsync(CancellationToken cancellationToken)
    {
        var rows = await (
            from p in db.Packs.AsNoTracking()
            where p.Kind == PackKind.Official && p.Slug != null
            join l in db.PackListings.AsNoTracking() on p.Id equals l.PackId
            orderby p.Title
            select new { p.Id, Slug = p.Slug!, p.Title, l.Visibility, l.Status })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new OfficialPackListingView(r.Id, r.Slug, r.Title, r.Visibility, r.Status, OfficialPackListings.Publisher, ProductVersion.Current))];
    }

    /// <summary>
    /// FR-484: an admin lists (<paramref name="listed"/>) or unlists an official pack on this instance (for example
    /// <c>markets</c> without Alpaca keys). 404 <c>NOT_FOUND</c> for a slug that isn't an official pack with a listing; 409
    /// <c>CONFLICT</c> when it is withdrawn. Repeating it is a no-op.
    /// </summary>
    public async Task<Result<OfficialPackListingView>> SetOfficialListedAsync(string slug, bool listed, PackActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var pack = await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Kind == PackKind.Official && p.Slug == slug, cancellationToken);
        var listing = pack is null ? null : await db.PackListings.FirstOrDefaultAsync(l => l.PackId == pack.Id, cancellationToken);
        if (pack is null || listing is null)
        {
            return Result.Failure<OfficialPackListingView>(new DomainError(ErrorCodes.NotFound, $"'{slug}' isn't an official pack."));
        }

        if (PackListingRules.CheckEditable(listing.Status == PackListingStatus.Withdrawn) is { } withdrawn)
        {
            return Result.Failure<OfficialPackListingView>(withdrawn);
        }

        var status = listed ? PackListingStatus.Listed : PackListingStatus.Unlisted;
        if (listing.Status != status)
        {
            var now = time.GetUtcNow();
            listing.Status = status;
            listing.UpdatedAt = now;
            db.AddEvent(
                EventTypes.PackListingChanged,
                null,
                new { packId = pack.Id, slug = pack.Slug, visibility = listing.Visibility.ToWire(), status = status.ToWire(), tags = listing.Tags },
                actor.Actor,
                now);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result.Failure<OfficialPackListingView>(new DomainError(ErrorCodes.Conflict, "Someone else changed this listing first. Reload and try again."));
            }
        }

        return Result.Success(new OfficialPackListingView(pack.Id, pack.Slug!, pack.Title, listing.Visibility, listing.Status, OfficialPackListings.Publisher, ProductVersion.Current));
    }

    /// <summary>FR-480: <paramref name="pack"/>'s listing as stored (or the defaults), with the latest published (not
    /// withdrawn) version's detail.</summary>
    public static async Task<PackListingView> ViewAsync(TevrinDbContext db, PackRecord pack, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(pack);
        var listing = await db.PackListings.AsNoTracking().FirstOrDefaultAsync(l => l.PackId == pack.Id, cancellationToken);
        var published = await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == pack.Id && v.State == PackVersionState.Published)
            .Select(v => new { Version = v.Version!, v.Snapshot })
            .ToListAsync(cancellationToken);
        var latest = published.MaxBy(v => PackVersionNumber.Parse(v.Version).Value);
        var detail = latest is null || pack.Slug is null ? null : Detail(pack.Slug, latest.Snapshot);
        return listing is null
            ? new PackListingView(pack.Id, pack.Slug, false, PackListingVisibility.Private, PackListingStatus.Listed, string.Empty, string.Empty, [], null, 0, latest?.Version, detail)
            : new PackListingView(
                pack.Id, pack.Slug, true, listing.Visibility, listing.Status, listing.Summary, listing.Description, listing.Tags, listing.UpdatedAt, listing.RowVersion, latest?.Version, detail);
    }

    /// <summary>FR-480: the detail of a stored snapshot; <c>null</c> when it doesn't load.</summary>
    public static ListingDetail? Detail(string slug, string storedSnapshot)
    {
        ArgumentNullException.ThrowIfNull(storedSnapshot);
        if (PackSnapshot.FromStored(storedSnapshot) is not { } snapshot || UserPackVersion.FromSnapshot(snapshot) is not { } version)
        {
            return null;
        }

        return PackListingDetail.Build(
            slug,
            version.Pipelines.Values.Select(p => p.Definition!),
            version.Schemas,
            version.Tools.Values,
            version.Rules.Rules.Values,
            version.Secrets);
    }
}
