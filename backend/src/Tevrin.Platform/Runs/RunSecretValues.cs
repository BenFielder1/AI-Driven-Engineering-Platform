using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Security;
using Tevrin.Platform.Access;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Platform.Runs;

/// <summary>
/// FR-455, FR-524, §4.122 (1.0.0, M103): the secret values a user pack run's tool calls and data source fetches send. In the
/// publisher's own project: the pack's (publisher's) values. In an app workspace: per secret, §4.122's choice against the
/// pinned version (who provides it, the app's value and the hosts it is confirmed for, the hosts the version sends it to):
/// the app's value (source <c>consumer</c>), the publisher's (source <c>publisher</c>), or none, so the call fails as an unset
/// secret does (never a silent fall back to the publisher's). The publisher's values are read only for secrets the publisher
/// provides there.
/// </summary>
public sealed class RunSecretValues(TevrinDbContext db, ISecretProtectors protectors, AppPackSecrets appSecrets, UserPackRuns userPacks) : IPackSecretSource
{
    public async Task<IReadOnlyDictionary<string, PackSecretValue>> GetAsync(PipelineRun run, IReadOnlyCollection<string> names, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(names);
        var none = new Dictionary<string, PackSecretValue>(StringComparer.Ordinal);
        if (run.PackVersionId is not { } versionId
            || await db.PackVersions.AsNoTracking().Where(v => v.Id == versionId).Select(v => (Guid?)v.PackId).FirstOrDefaultAsync(cancellationToken) is not { } packId)
        {
            return none;
        }

        var appId = await db.AppWorkspaces.AsNoTracking().Where(w => w.ProjectId == run.ProjectId).Select(w => (Guid?)w.AppId).FirstOrDefaultAsync(cancellationToken);
        if (appId is null)
        {
            return await PackSecretValues.LoadAsync(db, protectors, packId, names, cancellationToken);
        }

        if (await userPacks.LoadVersionAsync(versionId, cancellationToken) is not { } version)
        {
            return none;
        }

        var declared = PackListingDetail.Secrets(version.Tools.Values, version.Rules.Rules.Values, version.Secrets).ToDictionary(s => s.Name, StringComparer.Ordinal);
        var consumer = await appSecrets.LoadValuesAsync(appId.Value, packId, names, cancellationToken);
        var sources = names.Distinct(StringComparer.Ordinal).ToDictionary(
            name => name,
            name =>
            {
                var secret = declared.GetValueOrDefault(name);
                return ConsumerSecretRules.Resolve(
                    SecretRunContext.AppWorkspace,
                    secret?.ProvidedBy ?? UserPackSecretProvider.Publisher,
                    consumer.TryGetValue(name, out var value) ? new ConsumerSecretFacts(value.ConfirmedHosts) : null,
                    secret?.Hosts ?? []);
            },
            StringComparer.Ordinal);

        var publisherNames = sources.Where(s => s.Value == SecretValueSource.Publisher).Select(s => s.Key).ToList();
        var publisher = publisherNames.Count == 0 ? none : await PackSecretValues.LoadAsync(db, protectors, packId, publisherNames, cancellationToken);
        var values = new Dictionary<string, PackSecretValue>(StringComparer.Ordinal);
        foreach (var (name, source) in sources)
        {
            if (source == SecretValueSource.Consumer && consumer.TryGetValue(name, out var mine))
            {
                values[name] = mine with { Source = PackSecretValue.ConsumerSource };
            }
            else if (source == SecretValueSource.Publisher && publisher.TryGetValue(name, out var theirs))
            {
                values[name] = theirs with { Source = PackSecretValue.PublisherSource };
            }
        }

        return values;
    }
}
