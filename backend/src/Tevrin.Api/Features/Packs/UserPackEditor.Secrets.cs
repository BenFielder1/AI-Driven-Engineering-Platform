using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Security;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-455 (1.0.0, M91): a user pack's secrets. A value is stored as Data Protection ciphertext under its own purpose
/// (<see cref="SecretPurposes.PackSecret"/>) with its last 4 characters, never returned, never logged, and never in a
/// snapshot or an export. Only an Owner in a browser session sets, describes or removes one (the endpoints check); every
/// change writes an audit event naming the secret, never its value. A pack has at most 20 secrets (§4.103).
/// §4.122: a value is sent only to hosts an Owner confirmed. Setting a value confirms the hosts of the pack's tools that use
/// it at that moment; the Owner confirms or removes hosts with <c>PATCH … confirmedHosts</c>.
/// </summary>
internal sealed partial class UserPackEditor
{
    /// <summary>The longest secret value.</summary>
    public const int MaxSecretValueLength = 4_000;

    private const string NameField = "name";
    private const string ValueField = "value";

    /// <summary>
    /// FR-455: the pack's secrets, and every secret a tool names that nobody has set yet, by name. <paramref name="showLast4"/>
    /// (Owners) adds each value's last 4 characters.
    /// </summary>
    public async Task<Result<IReadOnlyList<PackSecretDto>>> ListSecretsAsync(Guid projectId, bool showLast4, CancellationToken cancellationToken)
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<IReadOnlyList<PackSecretDto>>(pack.Error!);
        }

        var packId = pack.Value.Id;
        var rows = await db.PackSecrets.AsNoTracking().Where(s => s.PackId == packId).ToListAsync(cancellationToken);
        var tools = await SecretUsesAsync(packId, cancellationToken);
        var names = rows.Select(r => r.Name).Union(PackSecretUses.Names(tools), StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return Result.Success<IReadOnlyList<PackSecretDto>>([.. names.Select(name =>
            rows.FirstOrDefault(r => r.Name == name) is { } row
                ? ToDto(row, showLast4, tools)
                : new PackSecretDto(name, null, PackSecretProvider.Publisher, false, null, null, UsedBy(tools, name), [], PackSecretHosts.HostsUsing(tools, name)))]);
    }

    /// <summary>FR-455: sets (or replaces) secret <paramref name="name"/>'s value, adding the secret when it is new; the
    /// value is confirmed for the hosts of the tools that use it now (§4.122).</summary>
    public Task<Result<PackSecretDto>> SetSecretAsync(Guid projectId, string name, SetPackSecretRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => SetSecretCoreAsync(projectId, name, request, cancellationToken), cancellationToken);

    private async Task<Result<PackSecretDto>> SetSecretCoreAsync(Guid projectId, string name, SetPackSecretRequest request, CancellationToken cancellationToken)
    {
        if (SecretValueProblem(request.Value) is { } invalid)
        {
            return Result.Failure<PackSecretDto>(invalid);
        }

        var secret = await SecretRowAsync(projectId, name, request.Description, create: true, cancellationToken);
        if (secret.IsFailure)
        {
            return Result.Failure<PackSecretDto>(secret.Error!);
        }

        var row = secret.Value;
        row.ValueEncrypted = protectors.ForPurpose(SecretPurposes.PackSecret).Protect(request.Value!);
        row.Last4 = LlmCredential.Last4Of(request.Value!);
        row.ConfirmedHosts = PackSecretHosts.HostsUsing(await SecretUsesAsync(row.PackId, cancellationToken), name);
        return await SavedSecretAsync(projectId, row, "value_set", cancellationToken);
    }

    /// <summary>FR-455, FR-522, §4.122: describes secret <paramref name="name"/> (adding it, without a value, when it is new),
    /// says who provides it (<c>publisher</c>, <c>either</c> or <c>consumer</c>; a data source's <c>base</c> secret stays the
    /// publisher's: 409 <c>CONFLICT</c>) and, when given, replaces the hosts its value is confirmed for. The description and
    /// provider are in the snapshot, so a change takes effect in the next published version.</summary>
    public Task<Result<PackSecretDto>> UpdateSecretAsync(Guid projectId, string name, UpdatePackSecretRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => UpdateSecretCoreAsync(projectId, name, request, cancellationToken), cancellationToken);

    private async Task<Result<PackSecretDto>> UpdateSecretCoreAsync(Guid projectId, string name, UpdatePackSecretRequest request, CancellationToken cancellationToken)
    {
        var hosts = PackSecretHosts.Check(request.ConfirmedHosts);
        if (hosts.IsFailure)
        {
            return Result.Failure<PackSecretDto>(hosts.Error!);
        }

        var secret = await SecretRowAsync(projectId, name, request.Description, create: true, cancellationToken);
        if (secret.IsFailure)
        {
            return Result.Failure<PackSecretDto>(secret.Error!);
        }

        // FR-522: a secret used as a data source's base must stay the publisher's (409 CONFLICT naming the data sources).
        if (request.ProvidedBy is { } provider && provider != secret.Value.ProvidedBy)
        {
            var rules = await db.PackRules.AsNoTracking()
                .Where(r => r.PackId == secret.Value.PackId && r.Type == UserPackRuleType.Fetch)
                .Select(r => new UserPackRule(r.Key, r.Type, r.Title, r.Definition, null))
                .ToListAsync(cancellationToken);
            if (Platform.Domain.Packs.PackSecretProviderRules.Check(name, UserPackContents.ToEngine(provider), rules) is { } baseSecret)
            {
                return Result.Failure<PackSecretDto>(baseSecret);
            }
        }

        secret.Value.ProvidedBy = request.ProvidedBy ?? secret.Value.ProvidedBy;
        if (request.ConfirmedHosts is not null)
        {
            secret.Value.ConfirmedHosts = hosts.Value;
        }

        return await SavedSecretAsync(projectId, secret.Value, request.ConfirmedHosts is null ? "updated" : "hosts_confirmed", cancellationToken);
    }

    /// <summary>FR-455: removes secret <paramref name="name"/> and its value. Tools naming it keep the name, with no value.</summary>
    public async Task<Result> DeleteSecretAsync(Guid projectId, string name, CancellationToken cancellationToken)
    {
        var secret = await SecretRowAsync(projectId, name, null, create: false, cancellationToken);
        if (secret.IsFailure)
        {
            return Result.Failure(secret.Error!);
        }

        db.PackSecrets.Remove(secret.Value);
        db.AddEvent(EventTypes.PackSecretChanged, projectId, new { name, change = "removed" }, currentUser.Actor, time.GetUtcNow());
        return await SaveAsync(cancellationToken) is { } error ? Result.Failure(error) : Result.Success();
    }

    /// <summary>
    /// The tracked secret <paramref name="name"/> of the project's pack (its description set when given). A new one is added
    /// when <paramref name="create"/>, within §4.103's limit (the pack row is locked by the caller's transaction); otherwise
    /// <c>NOT_FOUND</c>.
    /// </summary>
    private async Task<Result<PackSecret>> SecretRowAsync(Guid projectId, string name, string? description, bool create, CancellationToken cancellationToken)
    {
        if (!HttpToolRules.IsSecretName(name))
        {
            return Invalid<PackSecret>(NameField, "A secret name is 1–64 letters, digits and underscores, starting with a letter or underscore.");
        }

        if (description is not null && (description.Trim().Length > 1_000 || UserPackEdits.CheckText(("description", description)) is not null))
        {
            return Invalid<PackSecret>("description", "Use at most 1,000 characters.");
        }

        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackSecret>(pack.Error!);
        }

        var packId = pack.Value.Id;
        var row = await db.PackSecrets.FirstOrDefaultAsync(s => s.PackId == packId && s.Name == name, cancellationToken);
        if (row is null)
        {
            if (!create)
            {
                return Result.Failure<PackSecret>(new DomainError(ErrorCodes.NotFound, $"The secret '{name}' was not found in this pack."));
            }

            await db.Database.ExecuteSqlAsync($"SELECT id FROM packs WHERE id = {packId} FOR UPDATE", cancellationToken);
            if (PackLimits.CheckAddSecret(await db.PackSecrets.CountAsync(s => s.PackId == packId, cancellationToken)) is { } limit)
            {
                return Result.Failure<PackSecret>(limit);
            }

            row = db.PackSecrets.Add(new PackSecret { PackId = packId, Name = name }).Entity;
        }

        if (description is not null)
        {
            row.Description = description.Trim().Length == 0 ? null : description.Trim();
        }

        row.UpdatedBy = currentUser.UserId;
        row.UpdatedAt = time.GetUtcNow();
        return Result.Success(row);
    }

    private async Task<Result<PackSecretDto>> SavedSecretAsync(Guid projectId, PackSecret row, string change, CancellationToken cancellationToken)
    {
        db.AddEvent(EventTypes.PackSecretChanged, projectId, new { name = row.Name, change, confirmedHosts = row.ConfirmedHosts }, currentUser.Actor, time.GetUtcNow());
        if (await SaveAsync(cancellationToken) is { } error)
        {
            return Result.Failure<PackSecretDto>(error);
        }

        return Result.Success(ToDto(row, showLast4: true, await SecretUsesAsync(row.PackId, cancellationToken)));
    }

    /// <summary>FR-455, FR-516: the secret uses of the pack's tools and data sources (the names their headers and bases use,
    /// and their hosts).</summary>
    private async Task<IReadOnlyList<PackSecretUse>> SecretUsesAsync(Guid packId, CancellationToken cancellationToken)
    {
        var tools = await db.PackTools.AsNoTracking().Where(t => t.PackId == packId).ToListAsync(cancellationToken);
        var fetches = await db.PackRules.AsNoTracking().Where(r => r.PackId == packId && r.Type == UserPackRuleType.Fetch).ToListAsync(cancellationToken);
        return PackSecretUses.Of(tools.Select(ToEngine), fetches.Select(r => new UserPackRule(r.Key, r.Type, r.Title, r.Definition)));
    }

    private static IReadOnlyList<string> UsedBy(IReadOnlyList<PackSecretUse> uses, string name) => PackSecretUses.UsedBy(uses, name);

    private static PackSecretDto ToDto(PackSecret s, bool showLast4, IReadOnlyList<PackSecretUse> tools)
    {
        var hasValue = s.ValueEncrypted is not null;
        return new PackSecretDto(
            s.Name,
            s.Description,
            s.ProvidedBy,
            hasValue,
            showLast4 && hasValue ? s.Last4 : null,
            s.UpdatedAt,
            UsedBy(tools, s.Name),
            s.ConfirmedHosts,
            PackSecretHosts.Unconfirmed(tools, s.Name, s.ConfirmedHosts));
    }

    /// <summary>FR-455: 1–4,000 printable ASCII characters (a header value carries it, so no line breaks, control or
    /// non-ASCII characters).</summary>
    private static DomainError? SecretValueProblem(string? value) =>
        string.IsNullOrWhiteSpace(value) ? new DomainError(ErrorCodes.Validation, "A value is required.") { Field = ValueField }
        : value.Length > MaxSecretValueLength ? new DomainError(ErrorCodes.Validation, $"Use at most {MaxSecretValueLength} characters.") { Field = ValueField }
        : value.Any(char.IsControl) ? new DomainError(ErrorCodes.Validation, "A secret value can't contain line breaks or control characters.") { Field = ValueField }
        : value.Any(c => c > '~') ? new DomainError(ErrorCodes.Validation, "A secret value can contain only ASCII characters: it is sent in a request header.") { Field = ValueField }
        : null;
}

/// <summary>FR-455, FR-456: a pack's secret values by name with their confirmed hosts, decrypted for one call (a name with
/// no readable value is left out). Shared by the tool test and the runs' <see cref="IPackSecretSource"/>.</summary>
internal static class PackSecretValues
{
    public static async Task<IReadOnlyDictionary<string, PackSecretValue>> LoadAsync(
        TevrinDbContext db, ISecretProtectors protectors, Guid packId, IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, PackSecretValue>(StringComparer.Ordinal);
        if (names.Count == 0)
        {
            return values;
        }

        var wanted = names.ToList();
        var rows = await db.PackSecrets.AsNoTracking()
            .Where(s => s.PackId == packId && wanted.Contains(s.Name) && s.ValueEncrypted != null)
            .Select(s => new { s.Name, s.ValueEncrypted, s.ConfirmedHosts })
            .ToListAsync(cancellationToken);
        var protector = protectors.ForPurpose(SecretPurposes.PackSecret);
        foreach (var row in rows)
        {
            if (protector.TryUnprotect(row.ValueEncrypted!, out var value))
            {
                values[row.Name] = new PackSecretValue(value, row.ConfirmedHosts);
            }
        }

        return values;
    }
}

/// <summary>
/// FR-456: a user pack run's secrets come from the pack its pinned version belongs to, read when the tool is called (the
/// snapshot names secrets only), with the hosts each is confirmed for (§4.122). A run of an official pack has none.
/// </summary>
internal sealed class PackSecretSource(TevrinDbContext db, ISecretProtectors protectors) : IPackSecretSource
{
    public async Task<IReadOnlyDictionary<string, PackSecretValue>> GetAsync(PipelineRun run, IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(names);
        var packId = run.PackVersionId is { } versionId
            ? await db.PackVersions.AsNoTracking().Where(v => v.Id == versionId).Select(v => (Guid?)v.PackId).FirstOrDefaultAsync(cancellationToken)
            : null;
        return packId is { } id
            ? await PackSecretValues.LoadAsync(db, protectors, id, names, cancellationToken)
            : new Dictionary<string, PackSecretValue>(StringComparer.Ordinal);
    }
}
