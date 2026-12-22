using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Stack;

internal static class StackSourceQuery
{
    /// <summary>FR-642: how the stack of release version <paramref name="releaseVersionId"/> was asked for, or <c>null</c> for none.</summary>
    public static async Task<StackSource?> StackSourceAsync(this TevrinDbContext db, Guid? releaseVersionId, CancellationToken cancellationToken) =>
        releaseVersionId is { } id
            ? await db.ReleaseVersions.AsNoTracking().Where(v => v.Id == id).Select(v => (StackSource?)v.StackSource).FirstOrDefaultAsync(cancellationToken)
            : null;
}
