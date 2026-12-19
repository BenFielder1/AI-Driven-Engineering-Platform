using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Gates;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Api;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Notifications;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Notifications;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Approvals;

/// <summary>
/// FR-48: signed single-use one-click approval links (§6 <c>/api/approvals/:token</c>). The link opens a confirmation
/// page; the decision is taken only by the confirming POST, by a signed-in Owner of the gate's project (browser session).
/// Unknown or malformed tokens are 404. FR-611, FR-613 (1.1.0): links work for the gates of every project kind, and the
/// decision is the run's gate routes' (<see cref="PipelineGateDecisions"/>), so links sent before 1.1.0 still resolve.
/// </summary>
public static class ApprovalEndpoints
{
    public const int TokenMaxLength = 200;

    public static IEndpointRouteBuilder MapApprovalEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/approvals/{token}")
            .WithTags("Approvals")
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status410Gone);

        group.MapGet("/", GetApprovalLink)
            .WithName("GetApprovalLink")
            .WithSummary("What a one-click approval link would decide (Owner of the gate's project, browser session): the gate, project, decision and gated artifact. Reading never uses the link.")
            .Produces<ApprovalLinkViewDto>()
            .WithResponseDescriptions(
                (StatusCodes.Status200OK, "The link is valid, or its gate is no longer pending (status gate_closed)."),
                (StatusCodes.Status401Unauthorized, "UNAUTHENTICATED: sign in, then open the link again."),
                (StatusCodes.Status403Forbidden, "FORBIDDEN: the caller is not an Owner of the gate's project (or used an API token)."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: unknown or malformed token."),
                (StatusCodes.Status409Conflict, "LINK_USED: the link was already used."),
                (StatusCodes.Status410Gone, "LINK_EXPIRED: the link is older than 72 hours."));

        group.MapPost("/", ConfirmApprovalLink)
            .WithName("ConfirmApprovalLink")
            .WithSummary("Confirm the link's decision (Owner of the gate's project, browser session): approves or rejects the gate exactly as the run's gate routes do (FR-611: the same decision, for Build, engine and app projects), and uses up the link (and its sibling link for the same gate). Returns the run's gate DTO.")
            .Produces<PipelineGateDto>()
            .ProducesValidationProblem()
            .WithResponseDescriptions(
                (StatusCodes.Status200OK, "The gate as decided."),
                (StatusCodes.Status400BadRequest, "VALIDATION: comment too long."),
                (StatusCodes.Status401Unauthorized, "UNAUTHENTICATED: sign in, then open the link again."),
                (StatusCodes.Status403Forbidden, "FORBIDDEN: the caller is not an Owner of the gate's project (or used an API token); ANTIFORGERY: missing X-XSRF-TOKEN."),
                (StatusCodes.Status404NotFound, "NOT_FOUND: unknown or malformed token."),
                (StatusCodes.Status409Conflict, "LINK_USED (the link was already used), GATE_NOT_PENDING (the gate was decided or cancelled elsewhere), CONFLICT (a concurrent change), or the gate routes' other 409s (DEFINITION_UNAVAILABLE, PROVIDER_NOT_CONFIGURED, MODEL_UNAVAILABLE, ...)."),
                (StatusCodes.Status410Gone, "LINK_EXPIRED: the link is older than 72 hours."));

        return app;
    }

    private static async Task<Results<Ok<ApprovalLinkViewDto>, ProblemHttpResult>> GetApprovalLink(
        [MaxLength(TokenMaxLength)] string token,
        ICurrentUser currentUser,
        ApprovalLinkService links,
        TevrinDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var opened = await OpenAsync(token, currentUser, links, db, time, cancellationToken);
        if (opened.Problem is { } problem)
        {
            return problem;
        }

        var (link, gate) = (opened.Link!, opened.Gate!);
        var project = await db.Projects.AsNoTracking().Where(p => p.Id == gate.ProjectId).Select(p => new { p.Name, p.Kind }).FirstAsync(cancellationToken);
        ApprovalArtifactSummaryDto? artifact = null;
        if (project.Kind == ProjectKind.Sdlc && gate.ArtifactId is { } artifactId)
        {
            artifact = await db.Artifacts.Sdlc().AsNoTracking()
                .Where(a => a.Id == artifactId)
                .Select(a => new { a.Type, a.Version, a.Content })
                .FirstOrDefaultAsync(cancellationToken) is { } a
                    ? new ApprovalArtifactSummaryDto(a.Type, a.Version, FirstHeading(a.Content))
                    : null;
        }

        var appId = project.Kind == ProjectKind.App
            ? await db.AppWorkspaces.AsNoTracking().Where(w => w.ProjectId == gate.ProjectId).Select(w => (Guid?)w.AppId).FirstOrDefaultAsync(cancellationToken)
            : null;
        return TypedResults.Ok(new ApprovalLinkViewDto(
            gate.Id,
            gate.ProjectId,
            project.Name,
            gate.Type,
            link.Decision,
            artifact,
            link.ExpiresAt,
            gate.Status == GateStatus.Pending ? ApprovalLinkStatus.Valid : ApprovalLinkStatus.GateClosed,
            KeyWords.Humanise(gate.Type),
            gate.PipelineRunId,
            project.Kind,
            NotificationRules.GateLinkPath(project.Kind, gate.ProjectId, gate.PipelineRunId, appId)));
    }

    private static async Task<Results<Ok<PipelineGateDto>, ValidationProblem, ProblemHttpResult>> ConfirmApprovalLink(
        [MaxLength(TokenMaxLength)] string token,
        ConfirmApprovalLinkRequest? request,
        ICurrentUser currentUser,
        ApprovalLinkService links,
        TevrinDbContext db,
        PipelineGateDecisions decider,
        PipelineRunReader reader,
        IRunAccessPolicy access,
        GateService gates,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var opened = await OpenAsync(token, currentUser, links, db, time, cancellationToken);
        if (opened.Problem is { } problem)
        {
            return problem;
        }

        var (link, gate) = (opened.Link!, opened.Gate!);
        var now = time.GetUtcNow();

        // FR-48: the link is used up in the same transaction as the gate decision. The conditional update makes two
        // concurrent confirmations race on the row: only one marks it, the other gets LINK_USED and changes nothing.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var marked = await db.ApprovalLinks
            .Where(l => l.Id == link.Id && l.UsedAt == null && l.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsedAt, now), cancellationToken);
        if (marked == 0)
        {
            var current = await db.ApprovalLinks.AsNoTracking().FirstAsync(l => l.Id == link.Id, cancellationToken);
            return StateProblem(ApprovalTokens.State(current.ExpiresAt, current.UsedAt, now)) ?? ApiProblems.Of(ErrorCodes.LinkUsed, UsedTitle);
        }

        // The sibling link of the pair (approve ↔ reject) is void once either is used.
        await db.ApprovalLinks
            .Where(l => l.GateId == link.GateId && l.Id != link.Id && l.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.UsedAt, now), cancellationToken);

        // FR-611: decided as the run's gate routes decide it (PipelineGateDecisions), so a link, the run page and the gate
        // inbox give the same outcome, for Build, engine and app projects. Only a Build project's gate recorded before runs
        // were linked (no run id) is decided by the SDLC's gate service, and shown as its release version's run's gate.
        var approve = link.Decision == ApprovalLinkDecision.Approve;
        var kind = await db.Projects.AsNoTracking().Where(p => p.Id == gate.ProjectId).Select(p => p.Kind).FirstAsync(cancellationToken);
        PipelineRun? run;
        Result<ApprovalGate> decided;
        if (gate.PipelineRunId is null && kind == ProjectKind.Sdlc)
        {
            var gateRequest = new DecideGateRequest { Comment = request?.Comment };
            decided = approve
                ? await gates.ApproveAsync(gate.ProjectId, gate.Id, gateRequest, currentUser.RequiredUserId, currentUser.Actor, cancellationToken)
                : await gates.RejectAsync(gate.ProjectId, gate.Id, gateRequest, currentUser.RequiredUserId, currentUser.Actor, cancellationToken);
            run = gate.ReleaseVersionId is { } version
                ? await db.PipelineRuns.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.ProjectId == gate.ProjectId && r.PipelineId == SdlcPack.PipelineId && r.SubjectId == version, cancellationToken)
                : null;
        }
        else
        {
            run = gate.PipelineRunId is { } runId ? await reader.FindRunAsync(runId, cancellationToken) : null;
            if (run is null)
            {
                // Rolled back with the transaction: the link stays unused.
                return ApiProblems.NotFound("The gate's run was not found.");
            }

            decided = await decider.DecideAsync(run, gate.Id, approve, new PipelineGateDecision(request?.Comment, null, null), choice: null, cancellationToken);
        }

        if (decided.IsFailure)
        {
            // Rolled back with the transaction: the link stays unused.
            return ApiProblems.FromError(decided.Error!);
        }

        await transaction.CommitAsync(cancellationToken);
        var dto = (await reader.ToGateDtosAsync([decided.Value], cancellationToken, run))[0];
        return TypedResults.Ok(await access.CanReadPackContentAsync(gate.ProjectId, cancellationToken) ? dto : PackContentRedaction.Gate(dto));
    }

    private const string UsedTitle = "This approval link has already been used.";

    private sealed record OpenedLink(ApprovalLink? Link, ApprovalGate? Gate, ProblemHttpResult? Problem);

    /// <summary>Token → link (404), caller is an Owner of the gate's project (403; Admins too), then used (409) / expired (410).</summary>
    private static async Task<OpenedLink> OpenAsync(
        string token,
        ICurrentUser currentUser,
        ApprovalLinkService links,
        TevrinDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var link = await links.FindAsync(token, cancellationToken);
        var gate = link is null
            ? null
            : await db.ApprovalGates.AsNoTracking().FirstOrDefaultAsync(g => g.Id == link.GateId, cancellationToken);
        if (link is null || gate is null)
        {
            return new OpenedLink(null, null, ApiProblems.NotFound("This approval link is not valid."));
        }

        var userId = currentUser.RequiredUserId;
        var isOwner = await db.ProjectMembers.AsNoTracking()
            .AnyAsync(m => m.ProjectId == gate.ProjectId && m.UserId == userId && m.Role == ProjectRole.Owner, cancellationToken);
        if (!isOwner)
        {
            return new OpenedLink(null, null, ApiProblems.Forbidden("Only an Owner of the project can use this approval link."));
        }

        return StateProblem(ApprovalTokens.State(link.ExpiresAt, link.UsedAt, time.GetUtcNow())) is { } problem
            ? new OpenedLink(null, null, problem)
            : new OpenedLink(link, gate, null);
    }

    private static ProblemHttpResult? StateProblem(ApprovalLinkState state) => state switch
    {
        ApprovalLinkState.Used => ApiProblems.Of(ErrorCodes.LinkUsed, UsedTitle),
        ApprovalLinkState.Expired => ApiProblems.Of(ErrorCodes.LinkExpired, "This approval link has expired (links last 72 hours)."),
        _ => null,
    };

    /// <summary>The artifact's first Markdown heading, if any (the confirmation page's title).</summary>
    internal static string? FirstHeading(string content)
    {
        foreach (var line in (content ?? string.Empty).Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('#'))
            {
                var title = trimmed.TrimStart('#').Trim();
                if (title.Length > 0)
                {
                    return title.Length <= 200 ? title : title[..200];
                }
            }
        }

        return null;
    }
}
