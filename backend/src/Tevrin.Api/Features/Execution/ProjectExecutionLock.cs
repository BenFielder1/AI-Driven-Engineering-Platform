using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// FR-636: serialises the decisions about one project's steps in the database: a row lock on the project, held until the
/// transaction ends. Short work only: never held during a model call, a fetch or a push. It doesn't block foreign keys to the
/// project and doesn't change its <c>xmin</c>. A job row is always locked before the project, never after.
/// </summary>
public static class ProjectExecutionLock
{
    /// <summary>Takes the lock in the caller's transaction. Statements after it see what the previous holder committed.</summary>
    public static async Task TakeAsync(TevrinDbContext db, Guid projectId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The project's row is locked inside a transaction.");
        }

        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM projects WHERE id = {projectId} FOR NO KEY UPDATE", cancellationToken);
    }

    /// <summary>Runs <paramref name="work"/> under the lock in a transaction of its own, committed when it returns.</summary>
    public static async Task<T> RunAsync<T>(TevrinDbContext db, Guid projectId, Func<Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(work);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await TakeAsync(db, projectId, cancellationToken);
        var result = await work();
        await transaction.CommitAsync(cancellationToken);
        return result;
    }
}
