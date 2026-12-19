using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Gates;
using Tevrin.Domain.Access;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Runs;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.PipelineRuns;

/// <summary>
/// FR-299–FR-303, §2: the engine endpoints use the project's permissions through <see cref="IProjectAccess"/> (view:
/// 404 for projects the caller can't see). Visible projects are members' projects, or every project for Admins.
/// </summary>
internal sealed class ProjectRunAccessPolicy(IProjectAccess access, TevrinDbContext db, ICurrentUser currentUser, SystemRoleLookup roles) : IRunAccessPolicy
{
    public async Task<DomainError?> CheckViewAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(projectId, ProjectAction.View, cancellationToken);
        return grant.IsFailure ? grant.Error : null;
    }

    public async Task<IQueryable<Guid>> VisibleProjectIdsAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return db.Projects.Where(_ => false).Select(p => p.Id);
        }

        return await roles.GetAsync(userId, cancellationToken) == SystemRole.Admin
            ? db.Projects.Select(p => p.Id)
            : db.ProjectMembers.Where(m => m.UserId == userId).Select(m => m.ProjectId);
    }

    public async Task<IReadOnlyDictionary<Guid, InboxProject>> ProjectLabelsAsync(IReadOnlyCollection<Guid> projectIds, CancellationToken cancellationToken)
    {
        var ids = projectIds.ToList();
        return await db.Projects.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.Kind })
            .ToDictionaryAsync(p => p.Id, p => new InboxProject(p.Name, p.Kind), cancellationToken);
    }

    /// <summary>
    /// FR-500, §8 (1.0.0, M103): an app workspace (kind <c>app</c>) runs a pack its owner may not have written. Its
    /// pack content is readable only by an Admin, or when the pack is official, or by a member of the pack's authoring
    /// engine project (its publisher and their team). Every other project's is readable to whoever can view it.
    /// </summary>
    public async Task<bool> CanReadPackContentAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var ids = db.Projects.Where(p => p.Id == projectId).Select(p => p.Id);
        return await (await WithReadablePackContentAsync(ids, cancellationToken)).AnyAsync(cancellationToken);
    }

    public async Task<IQueryable<Guid>> WithReadablePackContentAsync(IQueryable<Guid> projectIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        var userId = currentUser.UserId;
        if (userId is { } id && await roles.GetAsync(id, cancellationToken) == SystemRole.Admin)
        {
            return projectIds;
        }

        var readableWorkspaces = db.AppWorkspaces
            .Where(w => db.Packs.Any(p => p.Id == w.PackId
                && (p.Kind == PackKind.Official || (userId != null && db.ProjectMembers.Any(m => m.ProjectId == p.ProjectId && m.UserId == userId)))))
            .Select(w => w.ProjectId);
        return projectIds.Where(pid => !db.Projects.Any(p => p.Id == pid && p.Kind == ProjectKind.App) || readableWorkspaces.Contains(pid));
    }
}

/// <summary>FR-301, FR-611: a Build project's gates are decided by <see cref="GateService"/> with the Owner rule
/// (<see cref="ProjectAction.DecideGate"/>), through the run's gate routes and one-click links alike
/// (<see cref="Tevrin.Engine.Api.PipelineGateDecisions"/>).</summary>
internal sealed class ProjectGateDecisionService(
    IProjectAccess access, ICurrentUser currentUser, GateService gates, TevrinDbContext db, SystemRoleLookup roles) : IGateDecisionService
{
    public async Task<DomainError?> CheckDecideAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(projectId, ProjectAction.DecideGate, cancellationToken);
        return grant.IsFailure ? grant.Error : null;
    }

    public async Task<IReadOnlySet<Guid>> DecidableProjectsAsync(IReadOnlyCollection<Guid> projectIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(projectIds);
        if (currentUser.UserId is not { } userId || projectIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var systemRole = await roles.GetAsync(userId, cancellationToken) ?? SystemRole.User;
        var ids = projectIds.ToList();
        var memberships = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.UserId == userId && ids.Contains(m.ProjectId))
            .Select(m => new { m.ProjectId, m.Role })
            .ToDictionaryAsync(m => m.ProjectId, m => (ProjectRole?)m.Role, cancellationToken);

        // The same matrix as IProjectAccess.CheckAsync(projectId, ProjectAction.DecideGate) for each listed project.
        return ids
            .Where(id => ProjectPermissions.Check(systemRole, memberships.GetValueOrDefault(id), ProjectAction.DecideGate) == AccessDecision.Allowed)
            .ToHashSet();
    }

    public Task<Result<ApprovalGate>> ApproveAsync(Guid projectId, Guid gateId, PipelineGateDecision decision, CancellationToken cancellationToken) =>
        gates.ApproveAsync(projectId, gateId, ToRequest(decision), currentUser.RequiredUserId, currentUser.Actor, cancellationToken);

    public Task<Result<ApprovalGate>> RejectAsync(Guid projectId, Guid gateId, PipelineGateDecision decision, CancellationToken cancellationToken) =>
        gates.RejectAsync(projectId, gateId, ToRequest(decision), currentUser.RequiredUserId, currentUser.Actor, cancellationToken);

    private static DecideGateRequest ToRequest(PipelineGateDecision decision) =>
        new() { Comment = decision.Comment, Decision = decision.Decision, TargetCheckpoint = decision.TargetCheckpoint };
}

/// <summary>
/// FR-331, FR-333, FR-335: run control uses the project's permissions: start, retry and inputs need
/// <see cref="ProjectAction.RunAgents"/> (Contributor), cancel and rollback <see cref="ProjectAction.Rollback"/> (Owner);
/// FR-336, FR-337: listing triggers needs <see cref="ProjectAction.View"/> (Viewer), managing them
/// <see cref="ProjectAction.ChangeSettings"/> (Owner); FR-352: project-scope artifacts are read with
/// <see cref="ProjectAction.View"/>, added with <see cref="ProjectAction.CreateDraft"/> (Contributor) and locked with
/// <see cref="ProjectAction.DecideArtifact"/> (Owner).
/// </summary>
internal sealed class ProjectRunControlAccess(IProjectAccess access, ICurrentUser currentUser, TevrinDbContext db) : IRunControlAccess
{
    public Guid? UserId => currentUser.UserId;

    public async Task<DomainError?> CheckAsync(Guid projectId, RunControlAction action, CancellationToken cancellationToken)
    {
        var projectAction = action switch
        {
            RunControlAction.Cancel or RunControlAction.Rollback => ProjectAction.Rollback,
            RunControlAction.ViewTriggers or RunControlAction.ViewArtifacts => ProjectAction.View,
            RunControlAction.ManageTriggers => ProjectAction.ChangeSettings,

            // FR-352: project-scope artifacts: contributors add versions; locking follows the artifact-approval role.
            RunControlAction.EditArtifacts => ProjectAction.CreateDraft,
            RunControlAction.LockArtifacts => ProjectAction.DecideArtifact,

            // FR-351: the agent feedback store: viewers list, contributors add (and delete their own), owners delete any.
            RunControlAction.ViewFeedback => ProjectAction.View,
            RunControlAction.AddFeedback => ProjectAction.CreateDraft,
            RunControlAction.ManageFeedback => ProjectAction.ChangeSettings,
            _ => ProjectAction.RunAgents,
        };
        var grant = await access.CheckAsync(projectId, projectAction, cancellationToken);
        return grant.IsFailure ? grant.Error : null;
    }

    public async Task<Tevrin.Engine.Domain.Gates.ApprovalMode> ProjectApprovalModeAsync(Guid projectId, CancellationToken cancellationToken) =>
        await ProjectApprovalModes.OfAsync(db, projectId, cancellationToken)
            ?? throw new InvalidOperationException($"Project {projectId} was not found.");

    /// <summary>FR-372: the users' display names (a project-artifact version's creator).</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> UserNamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
}

/// <summary>FR-336, FR-337: a triggered run's approval mode is its project's.</summary>
internal sealed class ProjectApprovalModes(TevrinDbContext db) : Tevrin.Engine.Runtime.Triggers.IProjectApprovalModes
{
    public Task<Tevrin.Engine.Domain.Gates.ApprovalMode?> FindAsync(Guid projectId, CancellationToken cancellationToken) =>
        OfAsync(db, projectId, cancellationToken);

    /// <summary>
    /// The project's approval mode, or <c>null</c> for an unknown project. FR-614: a Build project's is on its current run;
    /// an engine or app project's is its default for new runs (<see cref="Domain.Entities.Project.DefaultApprovalMode"/>).
    /// </summary>
    public static async Task<Tevrin.Engine.Domain.Gates.ApprovalMode?> OfAsync(TevrinDbContext db, Guid projectId, CancellationToken cancellationToken)
    {
        var project = await db.Projects.AsNoTracking().Where(p => p.Id == projectId)
            .Select(p => new { p.Kind, p.DefaultApprovalMode }).FirstOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return null;
        }

        var mode = project.Kind == Tevrin.Engine.Domain.Pipelines.ProjectKind.Sdlc
            ? (await db.ReadStateAsync(projectId, cancellationToken))?.ApprovalMode
            : project.DefaultApprovalMode;
        return mode ?? Domain.Projects.ProjectDefaults.Mode;
    }
}

/// <summary>FR-443: a project's kind and the engine pack id of the pack it is bound to (an official pack's slug).</summary>
internal sealed class ProjectPackBindings(TevrinDbContext db) : IProjectPackBindings
{
    public string SdlcPackId => SdlcPack.PackId;

    public async Task<ProjectPackBinding?> FindAsync(Guid projectId, CancellationToken cancellationToken) =>
        await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new ProjectPackBinding(p.Kind, db.Packs.Where(k => k.Id == p.PackId).Select(k => k.Slug).FirstOrDefault()))
            .FirstOrDefaultAsync(cancellationToken);
}

/// <summary>FR-300: the run's <c>state_transitions</c> (stage ids are the SDLC phases' wire values).</summary>
internal sealed class StateTransitionSource(TevrinDbContext db) : IPipelineTransitionSource
{
    public async Task<IReadOnlyList<PipelineTransitionRow>> ListAsync(Guid pipelineRunId, TimelineWindow window, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(window);
        var query = db.StateTransitions.AsNoTracking().Where(t => t.PipelineRunId == pipelineRunId);
        if (window.At is { } at)
        {
            query = query.Where(t => t.CreatedAt == at);
        }

        if (window.After is { } after)
        {
            query = query.Where(t => t.CreatedAt > after);
        }

        query = query.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id);
        if (window.Take is { } take)
        {
            query = query.Take(take);
        }

        var rows = await query.ToListAsync(cancellationToken);
        return [.. rows.Select(t => new PipelineTransitionRow(
            t.Id, t.CreatedAt, t.FromPhase?.ToWire(), t.ToPhase.ToWire(), t.Kind, t.Checkpoint, string.IsNullOrEmpty(t.Reason) ? null : t.Reason))];
    }
}

/// <summary>§4.57: notification jobs (FR-47) report what already happened, so they never make a run running (as the
/// rollback's active-job check leaves them out).</summary>
internal sealed class SdlcRunActivityPolicy : IRunActivityPolicy
{
    public IReadOnlyCollection<string> IgnoredJobTypes { get; } = [EngineJobTypes.Notification];
}

/// <summary>The engine endpoints' problems are the host's (<see cref="ApiProblems"/>, CLAUDE.md rule 4).</summary>
internal sealed class EngineProblems : IEngineProblems
{
    public ProblemHttpResult FromError(DomainError problem) => ApiProblems.FromError(problem);
}

/// <summary>Registration of the engine's generic API in the SDLC host (FR-299–FR-303).</summary>
public static class PipelineApiHosting
{
    public static IServiceCollection AddPipelineApiHost(this IServiceCollection services)
    {
        services.AddScoped<IRunAccessPolicy, ProjectRunAccessPolicy>();
        services.AddScoped<IGateDecisionService, ProjectGateDecisionService>();
        services.AddScoped<IGateDetailsSource, SdlcGateDetails>(); // FR-611: the SDLC details of the run's gate DTOs
        services.AddScoped<IAgentRunDetailsSource, Runs.SdlcAgentRunDetails>(); // FR-612: checkpoint, connection, legacy key
        services.AddScoped<IRunControlAccess, ProjectRunControlAccess>();
        services.AddScoped<Tevrin.Engine.Runtime.Triggers.IProjectApprovalModes, ProjectApprovalModes>();
        services.AddScoped<IProjectPackBindings, ProjectPackBindings>(); // FR-443: the kind rule on run starts and triggers
        services.AddScoped<Engine.Runtime.Packs.IUserPackStore, Tevrin.Platform.Packs.UserPackStore>(); // FR-463, FR-464: the database pack source
        services.AddScoped<Engine.Runtime.Tools.IPackSecretSource, Tevrin.Platform.Runs.RunSecretValues>(); // FR-456, FR-524: a run's pack secrets (§4.122 in app workspaces)
        services.AddEngineRunDriver(); // FR-331–FR-335: the run driver (stage.run) and run control
        services.AddScoped<IPipelineTransitionSource, StateTransitionSource>();
        services.AddSingleton<IEngineProblems, EngineProblems>();
        services.AddSingleton<IRunActivityPolicy, SdlcRunActivityPolicy>();
        return Tevrin.Engine.Api.EngineApiServiceCollectionExtensions.AddTevrinEngineApi(services);
    }
}
