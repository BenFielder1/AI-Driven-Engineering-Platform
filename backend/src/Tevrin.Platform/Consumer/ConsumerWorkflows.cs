using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Consumer;

/// <summary>FR-491: a workflow the app has active access to: its pack, title, listing summary and latest version.</summary>
public sealed record ConsumerWorkflowSummary(Guid PackId, string Slug, string Title, string Summary, bool Official, string? LatestVersion)
{
    public string Scope => ScopeRequestRules.PackScope(Slug);
}

/// <summary>FR-523: one secret of the described version that an app may or must provide, with the state of this app's
/// value for the hosts that version sends it to. Never a value.</summary>
public sealed record ConsumerWorkflowSecret(ListingSecret Secret, ConsumerSecretState State);

/// <summary>FR-491: a workflow version as an app discovers it: <see cref="Version"/> is the one described,
/// <see cref="Versions"/> the available (published, not withdrawn) ones, highest first.</summary>
public sealed record ConsumerWorkflowDetail(
    ConsumerWorkflowSummary Workflow,
    string Version,
    IReadOnlyList<string> Versions,
    WorkflowDescription Description,
    IReadOnlyList<ConsumerWorkflowSecret> Secrets);

/// <summary>
/// FR-491 (1.0.0, M103): what the consumer API lists and describes. <see cref="ListAsync"/> applies §4.111 check 6 to
/// every grant at once (an active grant, a pack that isn't withdrawn, a listing the app's owner still sees, §4.108), in two
/// queries. <see cref="DescribeAsync"/> runs after the route's §4.111 decision allowed the pack: a user pack's version
/// comes from its stored snapshot (cached by version, as runs load it), an official pack's from the registry at the
/// product version (FR-484).
/// </summary>
public sealed class ConsumerWorkflows(TevrinDbContext db, PipelineRegistryHost registry, UserPackVersionCache versions)
{
    /// <summary>FR-491: the workflows <paramref name="app"/> may use now, in title order, then slug.</summary>
    public async Task<IReadOnlyList<ConsumerWorkflowSummary>> ListAsync(ConsumerApp app, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        var owner = await db.Users.AsNoTracking()
            .Where(u => u.Id == app.OwnerUserId)
            .Select(u => new { u.Email, u.EmailConfirmed, u.SystemRole })
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null)
        {
            return [];
        }

        // §4.108: the same normalised, verified address and citext equality the marketplace uses.
        var address = owner.EmailConfirmed && ListingVisibilityRules.NormalizeEmail(owner.Email) is { Length: > 0 } normalized ? normalized : null;
        var ownerId = app.OwnerUserId;
        var rows = await (
            from a in db.AppPackAccess.AsNoTracking()
            where a.AppId == app.Id && a.State == AppPackAccessState.Active
            join p in db.Packs.AsNoTracking() on a.PackId equals p.Id
            join l in db.PackListings.AsNoTracking() on p.Id equals l.PackId
            where p.Slug != null && l.Status != PackListingStatus.Withdrawn
            select new
            {
                p.Id,
                p.Kind,
                Slug = p.Slug!,
                p.Title,
                l.Summary,
                l.Visibility,
                l.Status,
                Published = p.Kind == PackKind.Official || db.PackVersions.Any(v => v.PackId == p.Id && v.State == PackVersionState.Published),
                Member = p.ProjectId != null && db.ProjectMembers.Any(m => m.ProjectId == p.ProjectId && m.UserId == ownerId),
                Invited = address != null && db.PackInvites.Any(i => i.PackId == p.Id && i.Email == address),
            })
            .ToListAsync(cancellationToken);

        var viewer = new ListingViewer(owner.SystemRole == SystemRole.Admin, false, owner.Email, owner.EmailConfirmed);
        var usable = rows
            .Where(r => ListingVisibilityRules.See(
                new ListingFacts(r.Visibility == PackListingVisibility.Public, r.Status == PackListingStatus.Listed, false, r.Published),
                viewer with { IsMember = r.Member },
                r.Invited && address is not null ? [address] : []) != ListingSight.Hidden)
            .ToList();

        var userPacks = usable.Where(r => r.Kind == PackKind.User).Select(r => r.Id).ToList();
        var latest = userPacks.Count == 0
            ? []
            : (await db.PackVersions.AsNoTracking()
                .Where(v => userPacks.Contains(v.PackId) && v.State == PackVersionState.Published && v.Version != null)
                .Select(v => new { v.PackId, Version = v.Version! })
                .ToListAsync(cancellationToken))
                .GroupBy(v => v.PackId)
                .ToDictionary(g => g.Key, g => PackVersionNumber.Highest(g.Select(v => v.Version))?.ToString());

        return [.. usable
            .OrderBy(r => r.Title, StringComparer.Ordinal).ThenBy(r => r.Slug, StringComparer.Ordinal)
            .Select(r => new ConsumerWorkflowSummary(
                r.Id, r.Slug, r.Title, r.Summary, r.Kind == PackKind.Official,
                r.Kind == PackKind.Official ? ProductVersion.Current : latest.GetValueOrDefault(r.Id)))];
    }

    /// <summary>
    /// FR-491: the pack <paramref name="packId"/> at <paramref name="version"/> (or its latest published version), with its
    /// pipelines and the secrets <paramref name="app"/> may or must provide and whether it has. 404 <c>NOT_FOUND</c> for a
    /// version that isn't published (unknown, withdrawn or not a version number), or a pack with nothing published.
    /// </summary>
    public async Task<Result<ConsumerWorkflowDetail>> DescribeAsync(ConsumerApp app, Guid packId, string? version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        var row = await (
            from p in db.Packs.AsNoTracking()
            where p.Id == packId && p.Slug != null
            join l in db.PackListings.AsNoTracking() on p.Id equals l.PackId into listings
            from l in listings.DefaultIfEmpty()
            select new { p.Id, p.Kind, Slug = p.Slug!, p.Title, Summary = l == null ? string.Empty : l.Summary })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return NotFound("The workflow was not found.");
        }

        var official = row.Kind == PackKind.Official;
        var available = official ? [ProductVersion.Current] : await PublishedAsync(row.Id, cancellationToken);
        var chosen = Choose(available, version);
        if (chosen is null)
        {
            return NotFound(available.Count == 0
                ? "The workflow has no published version."
                : $"Version '{version?.Trim()}' of the workflow isn't available.");
        }

        var description = official ? Official(row.Slug) : await UserAsync(row.Id, row.Slug, chosen, cancellationToken);
        if (description is null)
        {
            return NotFound("The workflow's version couldn't be read.");
        }

        var stored = await db.AppPackSecrets.AsNoTracking()
            .Where(s => s.AppId == app.Id && s.PackId == row.Id)
            .Select(s => new { s.Name, s.ConfirmedHosts })
            .ToDictionaryAsync(s => s.Name, s => s.ConfirmedHosts, StringComparer.Ordinal, cancellationToken);
        var secrets = description.ConsumerSecrets
            .Select(s => new ConsumerWorkflowSecret(
                s,
                ConsumerSecretRules.State(stored.TryGetValue(s.Name, out var hosts) ? new ConsumerSecretFacts(hosts) : null, s.Hosts)))
            .ToList();

        var summary = new ConsumerWorkflowSummary(row.Id, row.Slug, row.Title, row.Summary, official, available[0]);
        return Result.Success(new ConsumerWorkflowDetail(summary, chosen, available, description, secrets));
    }

    /// <summary>The requested version as published (compared as version numbers, so <c>1.0</c> isn't <c>1.0.0</c> unless it
    /// parses equal), else the latest; <c>null</c> when there is none.</summary>
    private static string? Choose(IReadOnlyList<string> available, string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return available.Count == 0 ? null : available[0];
        }

        var wanted = PackVersionNumber.Parse(requested);
        return wanted.IsFailure
            ? null
            : available.FirstOrDefault(v => PackVersionNumber.Parse(v) is { IsSuccess: true } parsed && parsed.Value == wanted.Value);
    }

    /// <summary>A user pack's published (not withdrawn) versions, highest first.</summary>
    private async Task<IReadOnlyList<string>> PublishedAsync(Guid packId, CancellationToken cancellationToken)
    {
        var published = await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == packId && v.State == PackVersionState.Published && v.Version != null)
            .Select(v => v.Version!)
            .ToListAsync(cancellationToken);
        return [.. published.OrderByDescending(v => PackVersionNumber.Parse(v).Value)];
    }

    /// <summary>A user pack version's description, from its snapshot (read once per version, then cached).</summary>
    private async Task<WorkflowDescription?> UserAsync(Guid packId, string slug, string version, CancellationToken cancellationToken)
    {
        var stored = await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == packId && v.Version == version && v.State == PackVersionState.Published)
            .Select(v => new { v.Id })
            .FirstOrDefaultAsync(cancellationToken);
        if (stored is null)
        {
            return null;
        }

        if (!versions.TryGet(stored.Id, out var loaded))
        {
            var snapshot = await db.PackVersions.AsNoTracking().Where(v => v.Id == stored.Id).Select(v => v.Snapshot).FirstAsync(cancellationToken);
            if (PackSnapshot.FromStored(snapshot) is not { } parsed || UserPackVersion.FromSnapshot(parsed) is not { } read)
            {
                return null;
            }

            loaded = versions.Add(stored.Id, read);
        }

        return WorkflowDescriptions.Build(
            slug,
            official: false,
            [.. loaded.Pipelines.Values.Select(p => p.Definition!)],
            loaded.Schemas,
            loaded.Tools.Values,
            loaded.Rules.Rules.Values,
            loaded.Secrets);
    }

    /// <summary>FR-484: an official pack's description from its registered definitions and schemas; it declares no tools,
    /// rules with hosts or secrets an app provides. <c>null</c> when the registry failed to build.</summary>
    private WorkflowDescription? Official(string slug)
    {
        if (registry.Registry is not { } loaded)
        {
            return null;
        }

        var schemas = loaded.Packs.FirstOrDefault(p => string.Equals(p.PackId, slug, StringComparison.Ordinal))?.Schemas
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var definitions = loaded.Definitions.Where(d => d.IsValid && string.Equals(d.PackId, slug, StringComparison.Ordinal)).Select(d => d.Definition!).ToList();
        return WorkflowDescriptions.Build(slug, official: true, definitions, schemas, [], [], []);
    }

    private static Result<ConsumerWorkflowDetail> NotFound(string message) =>
        Result.Failure<ConsumerWorkflowDetail>(new DomainError(ErrorCodes.NotFound, message));
}
