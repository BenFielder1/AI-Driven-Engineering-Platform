using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Domain.Runs;

namespace Tevrin.Platform.Runs;

/// <summary>
/// FR-492, FR-500, §4.112 (1.0.0, M103): an app's workspaces. A workspace is the project of kind <c>app</c> for (app, pack,
/// subject), created on the subject's first run, named <c>"&lt;app name&gt; / &lt;slug&gt; / &lt;subject&gt;"</c>, with the app's
/// owner as its Owner and no LLM settings of its own (§4.115: its runs use the app's binding). At most
/// <see cref="AppRunLimits.WorkspacesPerPack"/> per app and pack (429 <c>QUOTA_EXCEEDED</c>, <c>workspaces</c>).
/// </summary>
public sealed class AppWorkspaces(TevrinDbContext db, TimeProvider time)
{
    /// <summary>The subject's workspace, created when it has none. Concurrent first runs create one: the creation holds the
    /// app's row lock, and a lost unique race reads the winner's.</summary>
    public async Task<Result<AppWorkspace>> ResolveAsync(AppRunCaller caller, string subject, AppRunLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(limits);
        if (await FindAsync(caller, subject, cancellationToken) is { } existing)
        {
            return Result.Success(existing);
        }

        try
        {
            return await CreateAsync(caller, subject, limits, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return await FindAsync(caller, subject, cancellationToken) is { } created
                ? Result.Success(created)
                : throw new InvalidOperationException("The workspace's unique key conflicted, but no workspace was found.", ex);
        }
    }

    /// <summary>FR-500: the owner deletes a workspace: its project goes, with its runs, artifacts and events (cascade), and the
    /// workspace row with it. <c>false</c> when the app has no such workspace.</summary>
    public async Task<bool> DeleteAsync(Guid appId, Guid workspaceId, string actor, CancellationToken cancellationToken)
    {
        var workspace = await db.AppWorkspaces.AsNoTracking().FirstOrDefaultAsync(w => w.Id == workspaceId && w.AppId == appId, cancellationToken);
        if (workspace is null)
        {
            return false;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var deleted = await db.Projects.Where(p => p.Id == workspace.ProjectId).ExecuteDeleteAsync(cancellationToken);
        db.AddHostEvent(EventTypes.ProjectDeleted, new { projectId = workspace.ProjectId, appId, workspaceId, subject = workspace.Subject }, actor, time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted > 0;
    }

    private Task<AppWorkspace?> FindAsync(AppRunCaller caller, string subject, CancellationToken cancellationToken) =>
        db.AppWorkspaces.AsNoTracking()
            .FirstOrDefaultAsync(w => w.AppId == caller.AppId && w.PackId == caller.PackId && w.Subject == subject, cancellationToken);

    private async Task<Result<AppWorkspace>> CreateAsync(AppRunCaller caller, string subject, AppRunLimits limits, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT id FROM developer_apps WHERE id = {caller.AppId} FOR UPDATE", cancellationToken);
        var app = await db.DeveloperApps.AsNoTracking()
            .Where(a => a.Id == caller.AppId)
            .Select(a => new { a.Name, a.OwnerUserId })
            .FirstOrDefaultAsync(cancellationToken);
        if (app is null)
        {
            return Result.Failure<AppWorkspace>(new DomainError(ErrorCodes.NotFound, "The app was not found."));
        }

        if (await FindAsync(caller, subject, cancellationToken) is { } existing)
        {
            return Result.Success(existing);
        }

        var now = time.GetUtcNow();
        var count = await db.AppWorkspaces.CountAsync(w => w.AppId == caller.AppId && w.PackId == caller.PackId, cancellationToken);
        if (AppRunRules.CheckQuota(new AppRunCounts(0, 0, count, NewWorkspace: true), limits, now) is { } quota)
        {
            return Result.Failure<AppWorkspace>(quota);
        }

        var project = new Project
        {
            Kind = ProjectKind.App,
            PackId = caller.PackId,
            Name = AppRunRules.WorkspaceName(app.Name, caller.Slug, subject),
            Description = $"Runs of the app {app.Name} for subject {subject}.",
            DefaultApprovalMode = ProjectDefaults.Mode,
            CreatedAt = now,
            UpdatedAt = now,
        };
        project.Slug = await ProjectSlugs.UniqueAsync(db, project.Name, project.Id, cancellationToken);
        db.Projects.Add(project);
        db.ProjectMembers.Add(new ProjectMembership { ProjectId = project.Id, UserId = app.OwnerUserId, Role = ProjectRole.Owner, CreatedAt = now });
        db.ProjectNotificationSettings.Add(new ProjectNotificationSettings { ProjectId = project.Id, Channels = [] });
        var workspace = new AppWorkspace { AppId = caller.AppId, PackId = caller.PackId, Subject = subject, ProjectId = project.Id, CreatedAt = now };
        db.AppWorkspaces.Add(workspace);
        db.AddEvent(
            EventTypes.ProjectCreated,
            project.Id,
            new { projectId = project.Id, name = project.Name, actor = caller.Actor, kind = "app", packId = caller.Slug, appId = caller.AppId, subject },
            caller.Actor,
            now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return Result.Success(workspace);
    }
}
