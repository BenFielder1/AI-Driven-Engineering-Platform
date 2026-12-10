using Microsoft.EntityFrameworkCore;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Runs;

namespace Tevrin.Platform.Runs;

/// <summary>FR-492, §4.113 (1.0.0, M103): the daily sweep of app idempotency keys past their 24 hours (an expired key no
/// longer replays, so its row is only kept until the next sweep).</summary>
public sealed class AppRunMaintenance(TevrinDbContext db, TimeProvider time)
{
    /// <summary>Deletes keys older than <see cref="AppRunRules.IdempotencyWindow"/>; returns how many.</summary>
    public Task<int> PruneIdempotencyKeysAsync(CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow() - AppRunRules.IdempotencyWindow;
        return db.IdempotencyKeys.Where(k => k.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
    }
}
