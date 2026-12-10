using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Security;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Access;

/// <summary>
/// FR-523: one of a granted workflow's <c>either</c> or <c>consumer</c> secrets as the app's owner sees it: its
/// description, the hosts the latest version sends it to, the state of the app's value and, when set, its last 4
/// characters and the hosts it is confirmed for. Never the value.
/// </summary>
public sealed record AppPackSecretView(
    string Name,
    string? Description,
    UserPackSecretProvider ProvidedBy,
    IReadOnlyList<string> Hosts,
    ConsumerSecretState State,
    string? Last4,
    IReadOnlyList<string> ConfirmedHosts,
    DateTimeOffset? UpdatedAt);

/// <summary>
/// FR-523, §4.122 (1.0.0, M102): an app's own values for a granted pack's secrets. Only <c>either</c> and <c>consumer</c>
/// secrets take one (a <c>publisher</c> secret is 400 <c>VALIDATION</c>). A value is stored as Data Protection ciphertext
/// under its own purpose (<see cref="SecretPurposes.AppPackSecret"/>) with its last 4 characters, never returned or logged,
/// and confirmed for the hosts listed when it was saved (<see cref="ConsumerSecretRules.CheckSet"/>). The app needs a grant
/// for the pack in any state (values survive removal) and its owner must still see the listing (§4.108); deleting the app deletes them. Each change locks the app row and
/// writes an audit event naming the secret, never the value. The endpoints check the owner and the browser session.
/// </summary>
public sealed class AppPackSecrets(TevrinDbContext db, ISecretProtectors protectors, TimeProvider time)
{
    /// <summary>FR-523: the workflow's secrets an app may provide, by name, with their state.</summary>
    public async Task<Result<IReadOnlyList<AppPackSecretView>>> ListAsync(DeveloperApp app, string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        var context = await ContextAsync(app, slug, lockPack: false, cancellationToken);
        if (context.IsFailure)
        {
            return Result.Failure<IReadOnlyList<AppPackSecretView>>(context.Error!);
        }

        var (pack, secrets) = context.Value;
        var stored = await StoredAsync(app.Id, pack.Id, cancellationToken);
        return Result.Success<IReadOnlyList<AppPackSecretView>>([.. secrets
            .Where(s => s.ProvidedBy != UserPackSecretProvider.Publisher)
            .Select(s => View(s, stored.GetValueOrDefault(s.Name)))]);
    }

    /// <summary>
    /// FR-523: gives or replaces the app's value for secret <paramref name="name"/> and confirms the hosts listed now, or,
    /// with no value, confirms the hosts for the stored one. 404 <c>NOT_FOUND</c> for a secret the latest version doesn't
    /// have; 400 <c>VALIDATION</c> for a <c>publisher</c> secret, a missing or bad value, or hosts that aren't exactly the
    /// ones listed.
    /// </summary>
    public async Task<Result<AppPackSecretView>> SetAsync(
        DeveloperApp app, string slug, string name, string? value, IReadOnlyList<string>? confirmHosts, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var context = await ContextAsync(app, slug, lockPack: true, cancellationToken);
        if (context.IsFailure)
        {
            return Result.Failure<AppPackSecretView>(context.Error!);
        }

        var (pack, secrets) = context.Value;
        var secret = secrets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));
        if (secret is null)
        {
            return Result.Failure<AppPackSecretView>(SecretNotFound(name));
        }

        if (ConsumerSecretRules.CheckProvider(name, secret.ProvidedBy) is { } publisherOnly)
        {
            return Result.Failure<AppPackSecretView>(publisherOnly);
        }

        if (await AccessLocks.AppsAsync(db, [app.Id], cancellationToken) == 0)
        {
            return Result.Failure<AppPackSecretView>(new DomainError(ErrorCodes.NotFound, "This app has no access to that workflow."));
        }

        var row = await db.AppPackSecrets.FirstOrDefaultAsync(s => s.AppId == app.Id && s.PackId == pack.Id && s.Name == name, cancellationToken);
        var hosts = ConsumerSecretRules.CheckSet(value, row is not null, confirmHosts, secret.Hosts);
        if (hosts.IsFailure)
        {
            return Result.Failure<AppPackSecretView>(hosts.Error!);
        }

        row ??= db.AppPackSecrets.Add(new AppPackSecret { AppId = app.Id, PackId = pack.Id, Name = name }).Entity;
        if (value is not null)
        {
            row.ValueEncrypted = protectors.ForPurpose(SecretPurposes.AppPackSecret).Protect(value);
            row.Last4 = ConsumerSecretRules.Last4(value);
        }

        var now = time.GetUtcNow();
        row.ConfirmedHosts = hosts.Value;
        row.UpdatedAt = now;
        db.AddHostEvent(
            EventTypes.AppPackSecretChanged,
            new { appId = app.Id, packId = pack.Id, slug = pack.Slug, name, change = value is null ? "hosts_confirmed" : "value_set", confirmedHosts = row.ConfirmedHosts },
            actor,
            now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(View(secret, row));
    }

    /// <summary>FR-523: removes the app's value for secret <paramref name="name"/> (a no-op when none is stored). 404
    /// <c>NOT_FOUND</c> for a name the latest version doesn't have and no value is stored under; 400 <c>VALIDATION</c>
    /// for a <c>publisher</c> secret.</summary>
    public async Task<Result> RemoveAsync(DeveloperApp app, string slug, string name, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var context = await ContextAsync(app, slug, lockPack: true, cancellationToken);
        if (context.IsFailure)
        {
            return Result.Failure(context.Error!);
        }

        var (pack, secrets) = context.Value;
        await AccessLocks.AppsAsync(db, [app.Id], cancellationToken);
        var row = await db.AppPackSecrets.FirstOrDefaultAsync(s => s.AppId == app.Id && s.PackId == pack.Id && s.Name == name, cancellationToken);
        var secret = secrets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));
        if (row is null)
        {
            // Nothing stored: a known consumer-capable secret is a no-op; anything else is refused as the PUT would be.
            return secret is null ? Result.Failure(SecretNotFound(name))
                : ConsumerSecretRules.CheckProvider(name, secret.ProvidedBy) is { } publisherOnly ? Result.Failure(publisherOnly)
                : Result.Success();
        }

        db.AppPackSecrets.Remove(row);
        db.AddHostEvent(EventTypes.AppPackSecretChanged, new { appId = app.Id, packId = pack.Id, slug = pack.Slug, name, change = "removed" }, actor, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// FR-524, §4.122 (for M103's run start and tool calls): the app's values for <paramref name="names"/> of the pack,
    /// decrypted, with the hosts each is confirmed for. A name with no stored or readable value is left out.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, PackSecretValue>> LoadValuesAsync(Guid appId, Guid packId, IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(names);
        var values = new Dictionary<string, PackSecretValue>(StringComparer.Ordinal);
        if (names.Count == 0)
        {
            return values;
        }

        var wanted = names.ToList();
        var rows = await db.AppPackSecrets.AsNoTracking()
            .Where(s => s.AppId == appId && s.PackId == packId && wanted.Contains(s.Name))
            .Select(s => new { s.Name, s.ValueEncrypted, s.ConfirmedHosts })
            .ToListAsync(cancellationToken);
        var protector = protectors.ForPurpose(SecretPurposes.AppPackSecret);
        foreach (var row in rows)
        {
            if (protector.TryUnprotect(row.ValueEncrypted, out var plain))
            {
                values[row.Name] = new PackSecretValue(plain, row.ConfirmedHosts);
            }
        }

        return values;
    }

    /// <summary>
    /// The pack <paramref name="slug"/> and its latest published version's secrets (with their hosts), when the app has a
    /// grant for it in any state (a removed one keeps its values, FR-523) and its owner may still see the listing (§4.108);
    /// else 404 <c>NOT_FOUND</c>. A change (<paramref name="lockPack"/>) takes the pack's shared lock before reading it,
    /// so a withdrawal or listing edit can't slip in between. An official pack, or one with no published version left,
    /// has no secrets an app provides.
    /// </summary>
    private async Task<Result<(PackRecord Pack, IReadOnlyList<ListingSecret> Secrets)>> ContextAsync(DeveloperApp app, string slug, bool lockPack, CancellationToken cancellationToken)
    {
        var notFound = Result.Failure<(PackRecord, IReadOnlyList<ListingSecret>)>(new DomainError(ErrorCodes.NotFound, "This app has no access to that workflow."));
        var packId = await db.Packs.AsNoTracking().Where(p => p.Slug == slug).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(cancellationToken);
        if (packId is not { } id)
        {
            return notFound;
        }

        if (lockPack)
        {
            await AccessLocks.SharePackAsync(db, id, cancellationToken);
        }

        var pack = await db.Packs.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        var listing = await db.PackListings.AsNoTracking().FirstOrDefaultAsync(l => l.PackId == id, cancellationToken);
        if (pack?.Slug is null || listing is null || !await db.AppPackAccess.AsNoTracking().AnyAsync(a => a.AppId == app.Id && a.PackId == id, cancellationToken))
        {
            return notFound;
        }

        var (_, sight) = await ListingSights.ForUserAsync(db, pack, listing, app.OwnerUserId, cancellationToken);
        if (sight == ListingSight.Hidden)
        {
            return notFound;
        }

        var published = await db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == pack.Id && v.State == PackVersionState.Published && v.Version != null)
            .Select(v => new { Version = v.Version!, v.Snapshot })
            .ToListAsync(cancellationToken);
        var latest = published.MaxBy(v => PackVersionNumber.Parse(v.Version).Value);
        IReadOnlyList<ListingSecret> secrets = latest is null ? [] : PackListings.Detail(pack.Slug, latest.Snapshot)?.Secrets ?? [];
        return Result.Success<(PackRecord, IReadOnlyList<ListingSecret>)>((pack, secrets));
    }

    private async Task<Dictionary<string, AppPackSecret>> StoredAsync(Guid appId, Guid packId, CancellationToken cancellationToken) =>
        await db.AppPackSecrets.AsNoTracking()
            .Where(s => s.AppId == appId && s.PackId == packId)
            .ToDictionaryAsync(s => s.Name, StringComparer.Ordinal, cancellationToken);

    private static AppPackSecretView View(ListingSecret secret, AppPackSecret? stored)
    {
        var facts = stored is null ? null : new ConsumerSecretFacts(stored.ConfirmedHosts);
        return new AppPackSecretView(
            secret.Name,
            secret.Description,
            secret.ProvidedBy,
            secret.Hosts,
            ConsumerSecretRules.State(facts, secret.Hosts),
            stored?.Last4,
            stored?.ConfirmedHosts ?? [],
            stored?.UpdatedAt);
    }

    private static DomainError SecretNotFound(string name) => new(ErrorCodes.NotFound, $"The workflow has no secret '{name}'.");
}
