using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Deployments;
using Tevrin.Domain.Entities;
using Tevrin.Domain.GitHub;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Infrastructure.Deployments;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Deployments;

/// <summary>A refused target action: the error and the platform it is about (for the <c>platform</c> of <c>PLATFORM_*</c> problems).</summary>
public sealed record DeploymentTargetFailure(DomainError Error, DeploymentProvider Platform);

public sealed partial class DeploymentTargetService
{
    private static readonly string[] TargetChange = ["target"];

    /// <summary>
    /// FR-143, FR-144 <c>PUT …/targets/:component</c> (the caller passed the Owner check): validates, binds the caller's
    /// connection, derives the build configuration and queues the <c>deployment_setup</c> job; the target is
    /// <c>configuring</c> until it finishes.
    /// </summary>
    public async Task<(DeploymentTargetDto? Target, DeploymentTargetFailure? Failure)> PutAsync(
        Guid projectId, DeploymentComponent component, PutDeploymentTargetRequest request, Guid callerId, bool callerIsAdmin, string actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var provider = request.Provider;

        // Neither create nor link: a rebind that keeps the target's resource when it has one on this provider.
        var current = await db.DeploymentTargets.AsNoTracking()
            .Where(t => t.ProjectId == projectId && t.Component == component)
            .Select(t => new { t.Provider, t.ResourceId })
            .FirstOrDefaultAsync(cancellationToken);
        var rebind = request.Create is null && request.Link is null
            && current is { ResourceId: not null } && current.Provider == provider;
        var facts = await inventory.FactsAsync(projectId, cancellationToken);
        var gitProvider = await db.ProjectGitSettings.AsNoTracking().Where(s => s.ProjectId == projectId)
            .Select(s => (GitProvider?)s.Provider).FirstOrDefaultAsync(cancellationToken) ?? GitProvider.Local;
        var valid = DeploymentTargetSetupRules.Validate(
            component, provider, facts.Composition, gitProvider, access.UsesFake, request.ConnectionId, request.Create?.Name, request.Create is not null, request.Link?.ResourceId, rebind);
        if (valid.IsFailure)
        {
            return Fail(valid.Error!, provider);
        }

        if (!access.UsesFake && !DeploymentPlatforms.ImplementedForReal(provider))
        {
            return Fail(new DomainError(ErrorCodes.PlatformError, $"{DeploymentPlatforms.DisplayName(provider)} deployments aren't supported yet."), provider);
        }

        Guid? connectionId = null;
        if (DeploymentPlatforms.NeedsConnection(provider))
        {
            var expected = DeploymentPlatforms.ConnectionProvider(provider);
            var ownerId = await db.PlatformConnections.AsNoTracking()
                .Where(c => c.Id == request.ConnectionId && c.Provider == expected)
                .Select(c => (Guid?)c.UserId)
                .FirstOrDefaultAsync(cancellationToken);
            var bindable = DeploymentSettingsRules.CanBind(callerId, ProjectRole.Owner, ownerId);
            if (bindable.IsFailure)
            {
                return Fail(bindable.Error! with { Field = "connectionId" }, provider);
            }

            connectionId = request.ConnectionId;
        }

        if (provider == DeploymentProvider.GithubPages && !access.UsesFake && await PagesPermissionProblemAsync(projectId, cancellationToken) is { } pagesProblem)
        {
            return Fail(pagesProblem, provider);
        }

        var now = time.GetUtcNow();
        var plan = DeploymentBuildRules.Derive(facts.Composition, component, provider, facts.Stack?.MigrateCommand);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await ProjectLocks.LockProjectAsync(db, projectId, cancellationToken);

        // FR-79: re-read the caller's role under the same lock as member demotions and removals, so a concurrent demotion
        // either commits first (and is seen here) or waits for this bind (and then clears it).
        var callerRole = await db.ProjectMembers.AsNoTracking()
            .Where(m => m.ProjectId == projectId && m.UserId == callerId)
            .Select(m => (ProjectRole?)m.Role)
            .FirstOrDefaultAsync(cancellationToken);
        if (!callerIsAdmin && callerRole != ProjectRole.Owner)
        {
            return Fail(callerRole is null
                ? new DomainError(ErrorCodes.NotFound, "The project was not found.")
                : new DomainError(ErrorCodes.Forbidden, "Your project role doesn't allow this action."), provider);
        }

        var target = await db.DeploymentTargets.FirstOrDefaultAsync(t => t.ProjectId == projectId && t.Component == component, cancellationToken);
        if (rebind && (target?.ResourceId is null || target.Provider != provider))
        {
            // The resource went away while this request waited for the lock.
            return Fail(new DomainError(ErrorCodes.Validation, "The deployment target is invalid.") { Details = ["create: Create a resource or link an existing one."] }, provider);
        }

        // FR-191: joining a group is explicit; a create or link without one leaves it, and a rebind keeps it.
        var previousGroup = target?.GroupId;
        if (request.GroupId is { } joining)
        {
            var group = await db.DeploymentGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == joining && g.ProjectId == projectId, cancellationToken);
            var part = component == DeploymentComponent.Frontend ? DeploymentPart.Frontend : DeploymentPart.Backend;
            var joinable = DeploymentGroupRules.CanJoin(facts.Composition, part, provider, group, access.UsesFake);
            if (joinable.IsFailure)
            {
                return Fail(joinable.Error!, provider);
            }
        }

        var payload = request.Create is { } create
            ? new DeploymentSetupPayload(projectId, Guid.Empty, true, create.Name, create.Region, create.Plan, null)
            : request.Link is { } link
                ? new DeploymentSetupPayload(projectId, Guid.Empty, false, null, null, null, link.ResourceId)
                : rebind
                    ? new DeploymentSetupPayload(projectId, Guid.Empty, false, null, null, null, target!.ResourceId)

                    // GitHub Pages without create or link: setup enables Pages on the repository (it takes no name).
                    : new DeploymentSetupPayload(projectId, Guid.Empty, true, null, null, null, null);
        if (target is null)
        {
            target = new DeploymentTarget { ProjectId = projectId, Component = component, Provider = provider };
            db.DeploymentTargets.Add(target);
        }
        else if (target.Provider != provider)
        {
            target.ResourceId = null;
            target.PreviewResourceId = null;
            target.PlatformProjectId = null;
            target.Name = null;
            target.ProductionUrl = null;
            target.PreviewUrl = null;
            await envSync.ResetAsync(projectId, component, cancellationToken);
        }
        else if (target.ResourceId is not null && request.Create is not null)
        {
            // A new resource on a finished target is a new project; only an unfinished create resumes in its own.
            target.PlatformProjectId = null;
        }

        target.Provider = provider;
        target.GroupId = request.GroupId ?? (rebind ? previousGroup : null);
        target.ConnectionId = connectionId;
        target.BoundByUserId = connectionId is null ? null : callerId;
        target.RootDirectory = plan.RootDirectory;
        target.BuildConfig = plan.Config;
        target.Status = DeploymentTargetStatus.Configuring;
        target.StatusReason = StepQueued;
        target.UpdatedAt = now;
        await CancelQueuedSetupAsync(projectId, target.Id, now, cancellationToken);
        jobs.Enqueue(
            SdlcJobTypes.DeploymentSetup,
            payload with { TargetId = target.Id },
            projectId,
            now);
        db.AddEvent(
            EventTypes.SettingsUpdated,
            projectId,
            new { projectId, section = "deployment", component = component.ToWire(), provider = provider.ToWire(), changes = TargetChange, mode = request.Create is not null ? "create" : request.Link is not null ? "link" : rebind ? "rebind" : "create" },
            actor,
            now);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Fail(new DomainError(ErrorCodes.Conflict, "The deployment target was changed by someone else. Reload and try again."), provider);
        }

        await transaction.CommitAsync(cancellationToken);
        await DeploymentGroups.RefreshAsync(db, projectId, target.GroupId, actor, now, cancellationToken);
        if (previousGroup != target.GroupId)
        {
            await DeploymentGroups.RefreshAsync(db, projectId, previousGroup, actor, now, cancellationToken);
        }

        LogQueued(logger, projectId, component, provider);
        return (await TargetDtoAsync(projectId, component, true, null, cancellationToken), null);
    }

    /// <summary>FR-144 <c>DELETE …/targets/:component</c>: unbinds and clears the target (the platform resource is never deleted).</summary>
    public async Task<DomainError?> DeleteAsync(Guid projectId, DeploymentComponent component, string actor, CancellationToken cancellationToken)
    {
        var target = await db.DeploymentTargets.FirstOrDefaultAsync(t => t.ProjectId == projectId && t.Component == component, cancellationToken);
        if (target is null)
        {
            return new DomainError(ErrorCodes.NotFound, "The deployment target was not found.");
        }

        var now = time.GetUtcNow();
        var group = target.GroupId;
        await CancelQueuedSetupAsync(projectId, target.Id, now, cancellationToken);
        db.DeploymentTargets.Remove(target);
        await envSync.ResetAsync(projectId, component, cancellationToken);
        db.AddEvent(
            EventTypes.SettingsUpdated,
            projectId,
            new { projectId, section = "deployment", component = component.ToWire(), changes = TargetChange, cleared = true },
            actor,
            now);
        await db.SaveChangesAsync(cancellationToken);

        // §4.22: derived values follow the remaining targets.
        var recomputed = await inventory.RecomputeDerivedAsync(projectId, await inventory.FactsAsync(projectId, cancellationToken), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        // The remaining targets drop what Tevrin no longer derives (the cleared target's resource is left as it is).
        await envSync.DeleteOnTargetsAsync(projectId, recomputed.Removed, cancellationToken);
        var pending = recomputed.Changed.ToList();
        if (pending.Count > 0)
        {
            await envSync.PushToTargetsAsync(projectId, pending, actor, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        // FR-191: the part left its group; the platform resource stays.
        await DeploymentGroups.RefreshAsync(db, projectId, group, actor, now, cancellationToken);
        return null;
    }

    /// <summary>FR-144 <c>POST …/targets/:component/verify</c>: the readiness checklist, checked with the platform.</summary>
    public async Task<(DeploymentVerifyDto? Result, DomainError? Error)> VerifyAsync(
        Guid projectId, DeploymentComponent component, ProjectRole? callerRole, string actor, CancellationToken cancellationToken)
    {
        var target = await db.DeploymentTargets.FirstOrDefaultAsync(t => t.ProjectId == projectId && t.Component == component, cancellationToken);
        if (target is null)
        {
            return (null, new DomainError(ErrorCodes.NotFound, "The deployment target was not found."));
        }

        var now = time.GetUtcNow();
        var facts = await inventory.FactsAsync(projectId, cancellationToken);
        var rows = await inventory.RowsAsync(projectId, facts, cancellationToken);
        var vcsHost = DeploymentPlatforms.VcsHost(facts.Composition);
        var connection = target.ConnectionId is { } id ? await db.PlatformConnections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken) : null;
        var connectionState = ConnectionState(target.Provider, connection);
        bool? gitAccess = null;
        string? gitMessage = null;
        var gitFix = DeploymentPlatforms.GitConnectUrl(target.Provider, vcsHost);
        bool? previewReady = PreviewReady(target);
        IReadOnlyList<string>? providerBranchMissing = null;
        var context = await access.ResolveAsync(target, cancellationToken);
        if (context.IsFailure)
        {
            gitMessage = context.Error!.Message;
        }
        else
        {
            try
            {
                var check = await context.Value.Provider.VerifyTargetAsync(context.Value.Auth, context.Value.TargetRef, cancellationToken);
                (gitAccess, gitMessage) = (check.GitAccess, check.GitMessage);
                previewReady = check.PreviewReady ?? previewReady;
                providerBranchMissing = check.BranchControlMissing;
            }
            catch (DeploymentProviderException ex)
            {
                if (ex.Failure == DeploymentFailure.CredentialRejected)
                {
                    await access.MarkInvalidAsync(context.Value.Connection?.Id, projectId, actor, now, cancellationToken);
                    connectionState = ReadinessConnection.Invalid;
                }

                gitMessage = DeploymentSettingsService.Message(ex);
                if (ex.Failure is DeploymentFailure.GitNotConnected or DeploymentFailure.PermissionMissing or DeploymentFailure.NotFound)
                {
                    gitAccess = false;
                }
            }
        }

        if (target.Provider == DeploymentProvider.GithubPages && !access.UsesFake && await PagesPermissionProblemAsync(projectId, cancellationToken) is { } pages)
        {
            (gitAccess, gitMessage, gitFix) = (false, pages.Message, pages.Reason);
        }
        else if (target.Provider == DeploymentProvider.GithubPages && !access.UsesFake
            && rows.Any(r => r.Public && r.HasValue && r.AppliesTo.Contains(DeploymentComponent.Frontend))
            && await VariablesPermissionProblemAsync(projectId, cancellationToken) is { } variables)
        {
            (gitAccess, gitMessage, gitFix) = (false, variables.Message, variables.Reason);
        }

        var (branch, branchPatterns) = await BranchControlAsync(projectId, target, providerBranchMissing, cancellationToken);
        var items = ReadinessRules.Checklist(new ReadinessInput(
            target.Provider,
            Checked: true,
            connectionState,
            DeploymentPlatforms.NeedsConnection(target.Provider) ? "/account/connections" : null,
            gitAccess,
            gitFix,
            gitMessage,
            EnvInventoryRules.MissingRequired(rows, component),
            branch,
            BranchControlPath(target.Provider, target.RootDirectory),
            previewReady,
            branchPatterns));
        var statusBefore = target.Status;
        (target.Status, target.StatusReason) = ReadinessRules.StatusAfterVerify(target.Status, target.StatusReason, items);
        target.UpdatedAt = now;

        // FR-155: once, as the target leaves ready. A connection problem was reported when the connection became invalid.
        if (statusBefore == DeploymentTargetStatus.Ready && target.Status == DeploymentTargetStatus.Attention && target.StatusReason != ReadinessRules.Connection)
        {
            DeploymentTargetEvents.Failed(
                db,
                target,
                target.StatusReason == ReadinessRules.GitAccess ? DeploymentTargetFailureReasons.GitAccessLost : DeploymentTargetFailureReasons.ReadinessFailed,
                null,
                actor,
                now);
        }

        await db.SaveChangesAsync(cancellationToken);
        var dto = await TargetDtoAsync(projectId, component, callerRole == ProjectRole.Owner, items, cancellationToken);
        return (new DeploymentVerifyDto(dto, dto.Readiness), null);
    }

    /// <summary>The card of one component (after a change).</summary>
    public async Task<DeploymentTargetDto> TargetDtoAsync(Guid projectId, DeploymentComponent component, bool canBind, IReadOnlyList<ReadinessItem>? items, CancellationToken cancellationToken)
    {
        var facts = await inventory.FactsAsync(projectId, cancellationToken);
        var rows = await inventory.RowsAsync(projectId, facts, cancellationToken);
        return await ToDtoAsync(projectId, component, facts.Targets.FirstOrDefault(t => t.Component == component), facts, rows, canBind, items, cancellationToken);
    }

    /// <summary>
    /// FR-143: <c>PLATFORM_PERMISSION_MISSING</c> (with the App's page) when the project's GitHub App installation token lacks
    /// Pages write; <c>UPSTREAM_ERROR</c> when GitHub can't mint one; <c>null</c> when allowed (or a PAT, checked at setup).
    /// </summary>
    private async Task<DomainError?> PagesPermissionProblemAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var resolved = await github.ResolveAsync(projectId, cancellationToken);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        if (resolved.Value?.InstallationPermissions is { } permissions && GitHubRules.PagesPermission(permissions) != GitHubPagesAccess.Granted)
        {
            return new DomainError(ErrorCodes.PlatformPermissionMissing, "The Tevrin GitHub App needs the Pages permission. Update it in GitHub settings, then accept it on the installation.")
            {
                Reason = await AppSettingsUrlAsync(cancellationToken),
            };
        }

        return null;
    }

    /// <summary>
    /// FR-145, FR-146: <c>PLATFORM_PERMISSION_MISSING</c> when the installation token lacks Variables write, so the project's
    /// public build-time values can't reach the Pages workflow; <c>null</c> when allowed (or a PAT, which reports nothing).
    /// </summary>
    private async Task<DomainError?> VariablesPermissionProblemAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var resolved = await github.ResolveAsync(projectId, cancellationToken);
        if (resolved.IsFailure)
        {
            return resolved.Error;
        }

        return resolved.Value?.InstallationPermissions is { } permissions && GitHubRules.VariablesPermission(permissions) != GitHubPagesAccess.Granted
            ? new DomainError(ErrorCodes.PlatformPermissionMissing, "The Tevrin GitHub App needs the Variables permission to pass build-time values to GitHub Pages. Update it in GitHub settings, then accept it on the installation.")
            {
                Reason = await AppSettingsUrlAsync(cancellationToken),
            }
            : null;
    }

    /// <summary>
    /// §4.18 <c>deploy_branch_control</c> as readiness: Vercel's <c>vercel.json</c>, Netlify's <c>netlify.toml</c> on the default
    /// branch, which must block every prefix the project uses (FR-233, §4.36). Also returns the patterns the message names: the
    /// missing ones when the config doesn't block them all, else the required ones. A platform whose branch control Tevrin
    /// configures (Cloudflare's preview exclusions, FR-234) reports it in <paramref name="providerMissing"/> from its verify:
    /// empty is Ok, otherwise Missing with those patterns.
    /// </summary>
    private async Task<(BranchControlState State, IReadOnlyList<string>? Patterns)> BranchControlAsync(
        Guid projectId, DeploymentTarget target, IReadOnlyList<string>? providerMissing, CancellationToken cancellationToken)
    {
        if (target.Provider == DeploymentProvider.GithubPages)
        {
            return (BranchControlState.NotApplicable, null);
        }

        var prefixes = await ExecutionQueries.BranchControlPrefixesAsync(db, projectId, cancellationToken);
        // Vercel's git.deploymentEnabled keys use tevrin/**; Netlify's ignore and Cloudflare's exclusions use tevrin/*.
        IReadOnlyList<string> Required() => target.Provider is DeploymentProvider.Vercel or DeploymentProvider.Fake
            ? [.. prefixes.Select(BranchControlRules.VercelPattern)]
            : [.. prefixes.Select(BranchControlRules.BranchGlob)];
        if (!access.UsesFake && providerMissing is not null)
        {
            return providerMissing.Count == 0 ? (BranchControlState.Ok, Required()) : (BranchControlState.Missing, providerMissing);
        }

        if (access.UsesFake || BranchControlPath(target.Provider, target.RootDirectory) is not { } path)
        {
            return (BranchControlState.PlatformManaged, Required());
        }

        var branch = await db.ProjectGitSettings.AsNoTracking().Where(s => s.ProjectId == projectId).Select(s => s.DefaultBranch).FirstOrDefaultAsync(cancellationToken) ?? "main";
        try
        {
            var files = await workingCopies.ReadCommittedAsync(projectId, branch, [path], cancellationToken);
            if (files.Count == 0)
            {
                return (BranchControlState.Missing, Required());
            }

            var content = files[0].Content;
            var missing = target.Provider == DeploymentProvider.Netlify
                ? BranchControlRules.NetlifyMissing(content, prefixes)
                : BranchControlRules.VercelMissing(content, prefixes);
            return missing.Count == 0 ? (BranchControlState.Ok, Required()) : (BranchControlState.Missing, missing);
        }
        catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException)
        {
            return (BranchControlState.Unknown, Required());
        }
    }

    private async Task CancelQueuedSetupAsync(Guid projectId, Guid targetId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var queued = await db.Jobs.Where(j => j.ProjectId == projectId && j.Type == SdlcJobTypes.DeploymentSetup && j.Status == JobStatus.Queued).ToListAsync(cancellationToken);
        foreach (var job in queued.Where(j => TryPayload(j.Payload)?.TargetId == targetId))
        {
            job.Status = JobPolicy.Cancel(job.Status);
            job.CompletedAt = now;
        }
    }

    private static (DeploymentTargetDto?, DeploymentTargetFailure?) Fail(DomainError error, DeploymentProvider platform) => (null, new DeploymentTargetFailure(error, platform));

    [LoggerMessage(Level = LogLevel.Information, Message = "Project {ProjectId}: {Component} target setup queued on {Provider}")]
    private static partial void LogQueued(ILogger logger, Guid projectId, DeploymentComponent component, DeploymentProvider provider);
}
