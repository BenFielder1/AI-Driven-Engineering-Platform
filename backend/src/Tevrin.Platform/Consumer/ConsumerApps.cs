using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.Platform.Consumer;

/// <summary>The developer app a consumer API token belongs to (§4.111 check 2).</summary>
public sealed record ConsumerApp(Guid Id, string ClientId, Guid OwnerUserId, DeveloperAppStatus Status)
{
    /// <summary>§4.111 check 2's fact: a disabled app is refused (a deleted one has no row: <see cref="ConsumerAppState.Missing"/>).</summary>
    public ConsumerAppState State => Status == DeveloperAppStatus.Active ? ConsumerAppState.Enabled : ConsumerAppState.Disabled;
}

/// <summary>FR-489, FR-490 (1.0.0, M103): the app behind a token's client id, read on every consumer API request so that
/// disabling or deleting it takes effect at once (one query).</summary>
public sealed class ConsumerApps(TevrinDbContext db)
{
    public Task<ConsumerApp?> FindByClientIdAsync(string clientId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(clientId);
        return db.DeveloperApps.AsNoTracking()
            .Where(a => a.ClientId == clientId)
            .Select(a => new ConsumerApp(a.Id, a.ClientId, a.OwnerUserId, a.Status))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
