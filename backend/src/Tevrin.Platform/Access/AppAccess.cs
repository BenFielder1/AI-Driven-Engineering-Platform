using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Access;

/// <summary>FR-486, FR-500: one of an app's grants as its owner sees it: the pack, its scope and the grant's state.</summary>
public sealed record AppGrantView(
    Guid PackId,
    string Slug,
    string Title,
    bool Official,
    string Scope,
    AppPackAccessState State,
    DateTimeOffset GrantedAt,
    DateTimeOffset ChangedAt);

/// <summary>FR-486: the grant after a request, and whether the request changed it (a new grant is 201; a repeat 200).</summary>
public sealed record AppGrantResult(AppGrantView Grant, bool Changed);

/// <summary>FR-488: runs of an app's workspaces in the last 30 days, for one published version.</summary>
public sealed record PackAccessRunCount(string Version, int Runs);

/// <summary>FR-488: an app with access to a pack, as the pack's Owners see it: no client id, run id, input, subject or
/// secret, only the app's name, its owner's display name (<c>null</c> once deleted), the grant and run counts.</summary>
public sealed record PackAccessAppView(
    Guid AppId,
    string AppName,
    string? OwnerName,
    AppPackAccessState State,
    DateTimeOffset GrantedAt,
    DateTimeOffset ChangedAt,
    IReadOnlyList<PackAccessRunCount> RunsLast30Days);

/// <summary>
/// FR-486–FR-488, §4.108, §4.109 (1.0.0, M102): apps' access to packs. The app's owner requests and removes a grant; the
/// pack's Owner (or an admin) lists the apps with access and blocks or unblocks one. The transitions are
/// <see cref="AppAccessRules"/>. Each change locks the pack (shared) and then the app, sets the grant, adds or removes the
/// client's <c>scp:pack:&lt;slug&gt;</c> permission and writes its audit event, in one transaction, so the auth host
/// refuses the scope (<c>invalid_scope</c>) from the next token request. The endpoints check who may act; the services
/// check that the app or pack belongs to them.
/// </summary>
public sealed class AppAccess(TevrinDbContext db, IOpenIddictApplicationManager applications, TimeProvider time)
{
    /// <summary>FR-488: how far back the publisher's run counts look.</summary>
    public static readonly TimeSpan RunCountWindow = TimeSpan.FromDays(30);

    /// <summary>The caller's own app (tracked), or <c>null</c> (404: another user's app doesn't leak).</summary>
    public Task<DeveloperApp?> OwnedAppAsync(Guid appId, Guid ownerId, CancellationToken cancellationToken) =>
        db.DeveloperApps.FirstOrDefaultAsync(a => a.Id == appId && a.OwnerUserId == ownerId, cancellationToken);

    /// <summary>FR-486, FR-500: the app's grants in every state, newest change first.</summary>
    public async Task<IReadOnlyList<AppGrantView>> ListForAppAsync(Guid appId, CancellationToken cancellationToken)
    {
        var rows = await (
            from a in db.AppPackAccess.AsNoTracking()
            where a.AppId == appId
            join p in db.Packs.AsNoTracking() on a.PackId equals p.Id
            where p.Slug != null
            orderby a.ChangedAt descending, p.Title
            select new { a.PackId, Slug = p.Slug!, p.Title, p.Kind, a.State, a.GrantedAt, a.ChangedAt })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new AppGrantView(
            r.PackId, r.Slug, r.Title, r.Kind == PackKind.Official, ScopeRequestRules.PackScope(r.Slug), r.State, r.GrantedAt, r.ChangedAt))];
    }

    /// <summary>
    /// FR-486, §4.108, §4.109: grants the app the pack <paramref name="slug"/>'s scope at once when the app's owner may see
    /// the listing and it is listed. 404 <c>NOT_FOUND</c> when the owner may not see it (or it doesn't exist); 403
    /// <c>ACCESS_BLOCKED</c>; 409 <c>PACK_NOT_LISTED</c>; 409 <c>LIMIT_EXCEEDED</c> (reason <c>grants</c>) past 50 active
    /// grants. Repeating it is a no-op. Official packs: the slug is the pack id.
    /// </summary>
    public async Task<Result<AppGrantResult>> RequestAsync(DeveloperApp app, string? slug, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (string.IsNullOrWhiteSpace(slug))
        {
            return Result.Failure<AppGrantResult>(new DomainError(ErrorCodes.Validation, "Choose a workflow.") { Field = "packSlug" });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The pack's lock comes before reading its row and listing, so a withdrawal or listing edit that commits first is
        // seen, and one that starts later waits for this grant (§4.109's lock order: pack, then app).
        var slugText = slug.Trim();
        var packId = await db.Packs.AsNoTracking().Where(p => p.Slug == slugText).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(cancellationToken);
        if (packId is { } id)
        {
            await AccessLocks.SharePackAsync(db, id, cancellationToken);
        }

        var pack = packId is null ? null : await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packId, cancellationToken);
        var listing = pack is null ? null : await db.PackListings.AsNoTracking().FirstOrDefaultAsync(l => l.PackId == pack.Id, cancellationToken);
        if (pack?.Slug is null || listing is null)
        {
            return Result.Failure<AppGrantResult>(AppAccessRules.Error(AccessRequestOutcome.NotFound)!);
        }

        if (await AccessLocks.AppsAsync(db, [app.Id], cancellationToken) == 0)
        {
            return Result.Failure<AppGrantResult>(AppAccessRules.Error(AccessRequestOutcome.NotFound)!);
        }

        var (facts, sight) = await ListingSights.ForUserAsync(db, pack, listing, app.OwnerUserId, cancellationToken);
        var grant = await db.AppPackAccess.FirstOrDefaultAsync(a => a.AppId == app.Id && a.PackId == pack.Id, cancellationToken);
        var active = await db.AppPackAccess.CountAsync(a => a.AppId == app.Id && a.State == AppPackAccessState.Active, cancellationToken);
        var outcome = AppAccessRules.Request(ListingVisibilityRules.RequestAccess(facts, sight), grant?.State.ToRules(), active);
        if (AppAccessRules.Error(outcome) is { } refused)
        {
            return Result.Failure<AppGrantResult>(refused);
        }

        if (outcome == AccessRequestOutcome.AlreadyActive)
        {
            return Result.Success(new AppGrantResult(View(grant!, pack), Changed: false));
        }

        var now = time.GetUtcNow();
        if (grant is null)
        {
            grant = db.AppPackAccess.Add(new AppPackAccess { AppId = app.Id, PackId = pack.Id }).Entity;
        }

        grant.State = AppPackAccessState.Active;
        grant.GrantedAt = now;
        grant.ChangedAt = now;
        grant.ChangedBy = actor;
        db.AddHostEvent(EventTypes.AppAccessChanged, Payload(app, pack, "granted"), actor, now);
        await ClientScopePermissions.SetAsync(applications, app.ClientId, ScopeRequestRules.PackScope(pack.Slug), granted: true, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new AppGrantResult(View(grant, pack), Changed: true));
    }

    /// <summary>FR-487: the app's owner removes its grant for pack <paramref name="slug"/> (it may request it again). 404
    /// <c>NOT_FOUND</c> without a grant; a removed grant is a no-op; a blocked or revoked one 409 <c>CONFLICT</c>.</summary>
    public async Task<Result> RemoveAsync(DeveloperApp app, string slug, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var pack = await PackBySlugAsync(slug, cancellationToken);
        if (pack?.Slug is null)
        {
            return Result.Failure(AppAccessRules.Error(new AccessTransition(AccessTransitionKind.NotFound, null), AccessEvent.OwnerRemoves)!);
        }

        await AccessLocks.SharePackAsync(db, pack.Id, cancellationToken);
        var changed = await ChangeAsync(app, pack, AccessEvent.OwnerRemoves, "removed", actor, cancellationToken);
        if (changed.IsFailure)
        {
            return Result.Failure(changed.Error!);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>FR-488: the apps with a grant (any state) for the engine project's pack, most recently changed first, with
    /// their runs of the last 30 days per published version.</summary>
    public async Task<Result<IReadOnlyList<PackAccessAppView>>> ListForPackAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var found = await UserPackOf.FindAsync(db, projectId, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<IReadOnlyList<PackAccessAppView>>(found.Error!);
        }

        var packId = found.Value.Id;
        var rows = await (
            from a in db.AppPackAccess.AsNoTracking()
            where a.PackId == packId
            join d in db.DeveloperApps.AsNoTracking() on a.AppId equals d.Id
            join u in db.Users.AsNoTracking() on d.OwnerUserId equals u.Id into owners
            from u in owners.DefaultIfEmpty()
            orderby a.ChangedAt descending, d.Name
            select new { a.AppId, d.Name, OwnerName = u == null ? null : u.Name, a.State, a.GrantedAt, a.ChangedAt })
            .ToListAsync(cancellationToken);
        var versions = (await db.PackVersions.AsNoTracking()
                .Where(v => v.PackId == packId && v.State != PackVersionState.Draft && v.Version != null)
                .Select(v => v.Version!)
                .ToListAsync(cancellationToken))
            .OrderByDescending(v => PackVersionNumber.Parse(v).Value)
            .ToList();

        // FR-488: each app's runs started in the last RunCountWindow in its workspaces for this pack, by the version they pin.
        var since = time.GetUtcNow() - RunCountWindow;
        var counted = await (
            from w in db.AppWorkspaces.AsNoTracking()
            where w.PackId == packId
            join r in db.PipelineRuns.AsNoTracking() on w.ProjectId equals r.ProjectId
            where r.StartedAt >= since && r.PackVersionId != null
            join v in db.PackVersions.AsNoTracking() on r.PackVersionId equals v.Id
            group r by new { w.AppId, v.Version } into g
            select new { g.Key.AppId, g.Key.Version, Runs = g.Count() })
            .ToListAsync(cancellationToken);
        var byApp = counted.ToLookup(c => c.AppId);
        return Result.Success<IReadOnlyList<PackAccessAppView>>([.. rows.Select(r =>
            new PackAccessAppView(r.AppId, r.Name, r.OwnerName, r.State, r.GrantedAt, r.ChangedAt, [.. versions.Select(v =>
                new PackAccessRunCount(v, byApp[r.AppId].Where(c => c.Version == v).Sum(c => c.Runs)))]))]);
    }

    /// <summary>
    /// FR-487, §4.109: the pack's Owner (or an admin) blocks (<paramref name="block"/>) or unblocks app
    /// <paramref name="appId"/>'s access to the engine project's pack. Blocking ends an active grant and refuses new
    /// requests (403 <c>ACCESS_BLOCKED</c>); unblocking leaves it removed, so the app must request again. 404
    /// <c>NOT_FOUND</c> when the app has no grant for the pack; 409 <c>CONFLICT</c> for a transition §4.109 doesn't allow
    /// (blocking a revoked grant, unblocking one that isn't blocked). Repeating a block is a no-op.
    /// </summary>
    public async Task<Result<PackAccessAppView>> SetBlockedAsync(Guid projectId, Guid appId, bool block, string actor, CancellationToken cancellationToken)
    {
        var found = await UserPackOf.FindAsync(db, projectId, cancellationToken);
        if (found.IsFailure)
        {
            return Result.Failure<PackAccessAppView>(found.Error!);
        }

        var pack = found.Value;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await AccessLocks.SharePackAsync(db, pack.Id, cancellationToken);
        var app = await db.DeveloperApps.AsNoTracking().FirstOrDefaultAsync(a => a.Id == appId, cancellationToken);
        if (app is null || pack.Slug is null)
        {
            return Result.Failure<PackAccessAppView>(AppAccessRules.Error(new AccessTransition(AccessTransitionKind.NotFound, null), AccessEvent.PublisherBlocks)!);
        }

        var @event = block ? AccessEvent.PublisherBlocks : AccessEvent.PublisherUnblocks;
        var changed = await ChangeAsync(app, pack, @event, block ? "blocked" : "unblocked", actor, cancellationToken);
        if (changed.IsFailure)
        {
            return Result.Failure<PackAccessAppView>(changed.Error!);
        }

        await transaction.CommitAsync(cancellationToken);
        var views = await ListForPackAsync(projectId, cancellationToken);
        return Result.Success(views.Value.Single(v => v.AppId == appId));
    }

    /// <summary>
    /// Applies <paramref name="event"/> to the app's grant for <paramref name="pack"/> under the app's lock: the state, the
    /// client permission when §4.109 moves it, and the audit event (saved; the caller commits). A repeat is a no-op.
    /// </summary>
    private async Task<Result> ChangeAsync(DeveloperApp app, PackRecord pack, AccessEvent @event, string change, string actor, CancellationToken cancellationToken)
    {
        var locked = await AccessLocks.AppsAsync(db, [app.Id], cancellationToken);
        var grant = locked == 0 ? null : await db.AppPackAccess.FirstOrDefaultAsync(a => a.AppId == app.Id && a.PackId == pack.Id, cancellationToken);
        var from = grant?.State.ToRules();
        var next = AppAccessRules.Next(from, @event);
        if (AppAccessRules.Error(next, @event) is { } refused)
        {
            return Result.Failure(refused);
        }

        if (next.Kind == AccessTransitionKind.Unchanged)
        {
            return Result.Success();
        }

        var now = time.GetUtcNow();
        grant!.State = next.To!.Value.ToStored();
        grant.ChangedAt = now;
        grant.ChangedBy = actor;
        db.AddHostEvent(EventTypes.AppAccessChanged, Payload(app, pack, change), actor, now);
        if (AppAccessRules.CarriesScope(from) != AppAccessRules.CarriesScope(next.To))
        {
            await ClientScopePermissions.SetAsync(applications, app.ClientId, ScopeRequestRules.PackScope(pack.Slug!), AppAccessRules.CarriesScope(next.To), cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private Task<PackRecord?> PackBySlugAsync(string slug, CancellationToken cancellationToken) =>
        db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug, cancellationToken);

    private static AppGrantView View(AppPackAccess grant, PackRecord pack) =>
        new(pack.Id, pack.Slug!, pack.Title, pack.Kind == PackKind.Official, ScopeRequestRules.PackScope(pack.Slug!), grant.State, grant.GrantedAt, grant.ChangedAt);

    internal static object Payload(DeveloperApp app, PackRecord pack, string change, string? reason = null) =>
        reason is null
            ? new { appId = app.Id, clientId = app.ClientId, packId = pack.Id, slug = pack.Slug, change }
            : new { appId = app.Id, clientId = app.ClientId, packId = pack.Id, slug = pack.Slug, change, reason };
}
