using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenIddict.Abstractions;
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
/// FR-479, FR-481 (1.0.0, M101): publishing an engine project's user pack, and withdrawing and restoring it. Every write
/// locks the pack row, so publishes, withdrawals and listing edits of one pack happen one at a time, and commits with its
/// audit event. The rules are <see cref="PackVersionNumber"/>, <see cref="PackPublishRules"/> and
/// <see cref="PackListingRules"/>; whether the pack can be published is <see cref="UserPackCompilation.CanPublish"/>.
/// The endpoints check the caller's role (Viewer reads, Owner or admin writes). Listings are in
/// <see cref="PackListings"/>.
/// </summary>
public sealed partial class PackPublisher(
    TevrinDbContext db,
    UserPackRuns userPacks,
    IOpenIddictScopeManager scopes,
    IPackAccessRevocation revocation,
    TimeProvider time)
{
    private const string UniqueViolation = "23505";

    private const string SlugIndex = "ix_packs_slug";

    private const string ScopeNameIndex = "ix_openiddict_scopes_name";

    private const string VersionIndex = "ux_pack_versions_pack_id_version";

    /// <summary>FR-479: the pack's published and withdrawn versions, highest first (drafts aren't listed).</summary>
    public async Task<Result<IReadOnlyList<PublishedPackVersion>>> ListVersionsAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await UserPackOf.FindAsync(db, projectId, publishing: true, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<IReadOnlyList<PublishedPackVersion>>(pack.Error!);
        }

        var packId = pack.Value.Id;
        var rows = await VersionsQuery(db, packId).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PublishedPackVersion>>([.. rows.OrderByDescending(v => PackVersionNumber.Parse(v.Version).Value)]);
    }

    /// <summary>
    /// FR-479: publishes the current draft as <see cref="PackPublishRequest.Version"/>. Checks, in order: 400
    /// <c>VERSION_INVALID</c>, 400 <c>VALIDATION</c> (notes; the slug's format, missing on the first publish or changed after
    /// it), 409 <c>PACK_SLUG_TAKEN</c> (reserved, used by another pack, or its scope name already exists), 409
    /// <c>VERSION_NOT_GREATER</c>, 409 <c>PACK_INVALID</c> (<see cref="UserPackCompilation.CanPublish"/>: a pipeline or rule
    /// with problems, no pipeline, or a used secret with no value that isn't consumer-provided), 409 <c>CONFLICT</c> (the
    /// content hash equals the latest published version's). The first publish also sets the slug, creates the scope
    /// <c>pack:&lt;slug&gt;</c> in OpenIddict's store and the listing (<c>private</c>, <c>listed</c>), all in one transaction.
    /// </summary>
    public async Task<Result<PublishedPackVersion>> PublishAsync(Guid projectId, PackPublishRequest request, PackActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        var number = PackVersionNumber.Parse(request.Version);
        if (number.IsFailure)
        {
            return Result.Failure<PublishedPackVersion>(number.Error!);
        }

        var notes = PackPublishRules.CheckNotes(request.Notes);
        if (notes.IsFailure)
        {
            return Result.Failure<PublishedPackVersion>(notes.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await LockedPackAsync(projectId, cancellationToken);
        if (locked.IsFailure)
        {
            return Result.Failure<PublishedPackVersion>(locked.Error!);
        }

        var pack = locked.Value;
        var slug = PackPublishRules.ChooseSlug(pack.Slug, request.Slug);
        if (slug.IsFailure)
        {
            return Result.Failure<PublishedPackVersion>(slug.Error!);
        }

        var scope = ScopeRequestRules.PackScope(slug.Value.Slug);
        if (slug.Value.IsFirstPublish && await SlugTakenAsync(pack.Id, slug.Value.Slug, scope, cancellationToken))
        {
            return Result.Failure<PublishedPackVersion>(PackKeys.SlugTaken());
        }

        var existing = await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == pack.Id && v.State != PackVersionState.Draft)
            .Select(v => new { Version = v.Version!, v.State, v.ContentHash })
            .ToListAsync(cancellationToken);
        if (PackVersionNumber.CheckGreater(number.Value, existing.Select(v => v.Version)) is { } notGreater)
        {
            return Result.Failure<PublishedPackVersion>(notGreater);
        }

        var content = await UserPackContents.LoadAsync(db, pack.Id, cancellationToken);
        var compiled = UserPackCompiler.Compile(content, slug: null, userPacks.OfficialNames(), cancellationToken);
        var blocking = PackPublishRules.BlockingSecrets(
            await MissingSecretsAsync(pack.Id, content, cancellationToken),
            content.Secrets.ToDictionary(s => s.Name, s => s.ProvidedBy, StringComparer.Ordinal));
        if (!compiled.CanPublish(blocking.Count))
        {
            return Result.Failure<PublishedPackVersion>(Invalid(content, compiled, blocking));
        }

        var latest = existing.Where(v => v.State == PackVersionState.Published).MaxBy(v => PackVersionNumber.Parse(v.Version).Value);
        if (PackPublishRules.CheckChanged(compiled.Snapshot!.ContentHash, latest?.ContentHash, latest?.Version) is { } unchanged)
        {
            return Result.Failure<PublishedPackVersion>(unchanged);
        }

        var now = time.GetUtcNow();
        var version = new PackVersion
        {
            PackId = pack.Id,
            State = PackVersionState.Published,
            Version = number.Value.ToString(),
            ContentHash = compiled.Snapshot.ContentHash,
            Snapshot = compiled.Snapshot.Json,
            Notes = notes.Value,
            PublishedBy = actor.UserId,
            PublishedAt = now,
            CreatedAt = now,
        };
        db.PackVersions.Add(version);
        if (slug.Value.IsFirstPublish)
        {
            pack.Slug = slug.Value.Slug;
            if (!await db.PackListings.AnyAsync(l => l.PackId == pack.Id, cancellationToken))
            {
                db.PackListings.Add(new PackListing { PackId = pack.Id, Visibility = PackListingVisibility.Private, Status = PackListingStatus.Listed, UpdatedAt = now });
            }
        }

        db.AddEvent(
            EventTypes.PackVersionPublished,
            projectId,
            new { packId = pack.Id, slug = slug.Value.Slug, version = version.Version, contentHash = version.ContentHash, firstPublish = slug.Value.IsFirstPublish },
            actor.Actor,
            now);
        try
        {
            if (slug.Value.IsFirstPublish)
            {
                // §4.109: the scope is created at the first publish and never renamed. OpenIddict's store saves the context,
                // so the version, the slug, the listing and the event are written with it, in this transaction.
                await scopes.CreateAsync(new OpenIddictScopeDescriptor { Name = scope, DisplayName = pack.Title }, cancellationToken);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation, ConstraintName: SlugIndex or ScopeNameIndex })
        {
            // Another pack took the slug (or its scope) between the check and the insert.
            return Result.Failure<PublishedPackVersion>(PackKeys.SlugTaken());
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation, ConstraintName: VersionIndex })
        {
            // A concurrent publish of the same version number won (the pack row lock makes this unlikely).
            return Result.Failure<PublishedPackVersion>(new DomainError(
                EngineErrorCodes.VersionNotGreater, $"Version {version.Version} is already published.")
            { Field = PackVersionNumber.Field });
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(await VersionsQuery(db, pack.Id, version.Id).FirstAsync(cancellationToken));
    }

    /// <summary>FR-481: withdraws published version <paramref name="versionText"/>: 404 <c>NOT_FOUND</c> when the pack
    /// never published it, 409 <c>CONFLICT</c> when it is already withdrawn. New runs of it are refused
    /// (<see cref="PackVersionResolver"/>); runs already pinned to it finish.</summary>
    public async Task<Result<PublishedPackVersion>> WithdrawVersionAsync(Guid projectId, string versionText, PackActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await LockedPackAsync(projectId, cancellationToken);
        if (locked.IsFailure)
        {
            return Result.Failure<PublishedPackVersion>(locked.Error!);
        }

        var pack = locked.Value;
        var number = PackVersionNumber.Parse(versionText);
        var canonical = number.IsSuccess ? number.Value.ToString() : null;
        var row = canonical is null
            ? null
            : await db.PackVersions.FirstOrDefaultAsync(v => v.PackId == pack.Id && v.Version == canonical && v.State != PackVersionState.Draft, cancellationToken);
        if (row is null)
        {
            return Result.Failure<PublishedPackVersion>(new DomainError(ErrorCodes.NotFound, $"Version '{versionText}' was not found."));
        }

        if (PackListingRules.CheckWithdrawVersion(row.Version!, row.State == PackVersionState.Withdrawn) is { } already)
        {
            return Result.Failure<PublishedPackVersion>(already);
        }

        row.State = PackVersionState.Withdrawn;
        db.AddEvent(EventTypes.PackVersionWithdrawn, projectId, new { packId = pack.Id, slug = pack.Slug, version = row.Version }, actor.Actor, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(await VersionsQuery(db, pack.Id, row.Id).FirstAsync(cancellationToken));
    }

    /// <summary>
    /// FR-481: withdraws the whole pack: its listing becomes <c>withdrawn</c> (hidden; new runs refused with
    /// <c>PACK_VERSION_UNAVAILABLE</c>) and every app's active access is revoked (<see cref="IPackAccessRevocation"/>). 409
    /// <c>CONFLICT</c> before the first publish or when already withdrawn.
    /// </summary>
    public Task<Result<PackListingView>> WithdrawAsync(Guid projectId, PackActor actor, CancellationToken cancellationToken) =>
        ChangeStatusAsync(projectId, actor, withdraw: true, cancellationToken);

    /// <summary>FR-481: undoes a withdrawal: the listing becomes <c>unlisted</c>, so its Owner lists it again when ready;
    /// apps must request access again. 409 <c>CONFLICT</c> when the pack isn't withdrawn.</summary>
    public Task<Result<PackListingView>> RestoreAsync(Guid projectId, PackActor actor, CancellationToken cancellationToken) =>
        ChangeStatusAsync(projectId, actor, withdraw: false, cancellationToken);

    private async Task<Result<PackListingView>> ChangeStatusAsync(Guid projectId, PackActor actor, bool withdraw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await LockedPackAsync(projectId, cancellationToken);
        if (locked.IsFailure)
        {
            return Result.Failure<PackListingView>(locked.Error!);
        }

        var pack = locked.Value;
        var listing = await db.PackListings.FirstOrDefaultAsync(l => l.PackId == pack.Id, cancellationToken);
        var isWithdrawn = listing?.Status == PackListingStatus.Withdrawn;
        var refusal = withdraw
            ? PackListingRules.CheckWithdraw(listing is not null && pack.Slug is not null, isWithdrawn)
            : PackListingRules.CheckRestore(isWithdrawn);
        if (refusal is not null)
        {
            return Result.Failure<PackListingView>(refusal);
        }

        var now = time.GetUtcNow();
        listing!.Status = withdraw ? PackListingStatus.Withdrawn : PackListingStatus.Unlisted;
        listing.UpdatedAt = now;
        if (withdraw)
        {
            await revocation.RevokeAllAsync(pack.Id, ScopeRequestRules.PackScope(pack.Slug!), actor.Actor, cancellationToken);
        }

        db.AddEvent(EventTypes.PackWithdrawn, projectId, new { packId = pack.Id, slug = pack.Slug, change = withdraw ? "withdrawn" : "restored" }, actor.Actor, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(await PackListings.ViewAsync(db, pack, cancellationToken));
    }

    /// <summary>The project's user pack (tracked), its row locked until the transaction ends.</summary>
    private async Task<Result<PackRecord>> LockedPackAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var found = await UserPackOf.FindAsync(db, projectId, publishing: true, cancellationToken);
        if (found.IsFailure)
        {
            return found;
        }

        var packId = found.Value.Id;
        await db.Database.ExecuteSqlAsync($"SELECT id FROM packs WHERE id = {packId} FOR UPDATE", cancellationToken);
        return Result.Success(await db.Packs.SingleAsync(p => p.Id == packId, cancellationToken));
    }

    /// <summary>§4.103, §4.109: another pack has the slug (case-insensitively: the column is <c>citext</c>), or its scope
    /// name exists already (a scope is never reused).</summary>
    private async Task<bool> SlugTakenAsync(Guid packId, string slug, string scope, CancellationToken cancellationToken) =>
        await db.Packs.AsNoTracking().AnyAsync(p => p.Id != packId && p.Slug == slug, cancellationToken)
        || await scopes.FindByNameAsync(scope, cancellationToken) is not null;

    /// <summary>FR-467: the secrets the pack's tools and data sources use that have no publisher value.</summary>
    private async Task<IReadOnlyList<string>> MissingSecretsAsync(Guid packId, UserPackContent content, CancellationToken cancellationToken)
    {
        var withValue = await db.PackSecrets.AsNoTracking()
            .Where(s => s.PackId == packId && s.ValueEncrypted != null)
            .Select(s => s.Name)
            .ToListAsync(cancellationToken);
        return [.. PackSecretUses.Names(PackSecretUses.Of(content.Tools, content.Rules)).Except(withValue, StringComparer.Ordinal)];
    }

    /// <summary>409 <c>PACK_INVALID</c> listing every problem: the pipelines' and rules' diagnostics, a pack with no
    /// pipeline, and each used secret with no value that the publisher must provide.</summary>
    private static DomainError Invalid(UserPackContent content, UserPackCompilation compiled, IReadOnlyList<string> blocking)
    {
        var error = UserPackRuns.Invalid(compiled.Diagnostics, compiled.RuleDiagnostics);
        IReadOnlyList<string> extra =
        [
            .. content.Pipelines.Count == 0 ? ["The pack has no pipeline to publish."] : Array.Empty<string>(),
            .. blocking.Select(name => $"The secret '{name}' has no value. Set it, or make it consumer-provided."),
        ];
        return error with { Details = [.. error.Details, .. extra] };
    }

    /// <summary>
    /// The pack's published and withdrawn versions (only <paramref name="versionId"/> when given) with the publisher's name.
    /// Every filter is applied before the projection: EF can't translate a member of a record built by its constructor, so
    /// filtering the projected rows (<c>.FirstAsync(v =&gt; v.Id == id)</c>) throws at run time.
    /// </summary>
    public static IQueryable<PublishedPackVersion> VersionsQuery(TevrinDbContext db, Guid packId, Guid? versionId = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        return from v in db.PackVersions.AsNoTracking()
               where v.PackId == packId && v.State != PackVersionState.Draft && (versionId == null || v.Id == versionId)
               join u in db.Users.AsNoTracking() on v.PublishedBy equals (Guid?)u.Id into users
               from u in users.DefaultIfEmpty()
               select new PublishedPackVersion(v.Id, v.Version!, v.State, v.ContentHash, v.Notes, v.PublishedBy, u == null ? null : u.Name, v.PublishedAt);
    }
}
