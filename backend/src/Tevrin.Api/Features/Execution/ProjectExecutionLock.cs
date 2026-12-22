using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// FR-636: serialises the decisions about one project's steps in the database: a row lock on the project, held until the
/// transaction ends. Short work only: never held during a model call, a fetch or a push. It doesn't block foreign keys to the
/// project and doesn't change its <c>xmin</c>.
/// <para>
/// <b>Lock order.</b> Whoever needs several takes them in this order, and waits for none of an earlier number while holding a
/// later one:
/// </para>
/// <list type="number">
/// <item>the step's run (<see cref="StepRunRegistry"/>). Stopping a step waits for it to leave, so a stop comes after the
/// caller's commit, with nothing held;</item>
/// <item>the project's turn to join (<see cref="StepJoinTurns"/>);</item>
/// <item>the working copy's lock (inside <c>IWorkingCopies</c> and <c>IStepCheckouts</c>), held for up to minutes by a fetch, a
/// clone or a push. So no git call is made under 4 to 6; the join takes 5 inside 3 (<c>StepJoinGuard</c>);</item>
/// <item>a job's row (the worker's completion and its hooks, a rollback, an approval that cancels queued jobs, a dead letter's
/// retry);</item>
/// <item>the project's row: this lock, or an update of the project;</item>
/// <item>the rows of its steps.</item>
/// </list>
/// EF doesn't keep to this by itself: one save updates its tables in the order of their names (<c>execution_steps</c>, <c>jobs</c>,
/// <c>projects</c>). So a save that changes steps a job may be working on, together with the project, takes this lock first
/// (an approval, a rollback). A gate's "continue" doesn't need to: it changes blocked steps, and no job works on those.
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
