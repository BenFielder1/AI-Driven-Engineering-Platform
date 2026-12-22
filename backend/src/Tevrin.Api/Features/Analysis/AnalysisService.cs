using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Agents;
using Tevrin.Api.Features.Lifecycle;
using Tevrin.Api.Features.Refinement;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Jobs;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Artifacts;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Releases;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Stack;

namespace Tevrin.Api.Features.Analysis;

/// <summary>
/// FR-180–FR-185: the Analysis page (<c>GET /analysis</c>) and re-running the Stack Analyst (<c>POST /analysis/run</c>). The
/// rules are <see cref="StackProfile"/>'s; this service reads the rows and queues the job.
/// </summary>
public sealed partial class AnalysisService(
    TevrinDbContext db,
    RefinementService refinement,
    ProjectStackService stacks,
    VersionStackReader compositions,
    StackConnectionReader connections,
    IStackCatalog catalogs,
    JobEnqueuer jobs,
    TimeProvider time,
    ILogger<AnalysisService> logger)
{
    /// <summary>
    /// The Analysis page of <paramref name="releaseVersionId"/>, or of the project's current release version when it's
    /// <c>null</c> (FR-182: a past version's page shows that version's summary, run and profile). <c>NOT_FOUND</c> for an
    /// unknown project, a project without versions, or a version that isn't the project's. A version other than the current
    /// one is read-only: it can't be approved or continued.
    /// </summary>
    public async Task<Result<AnalysisDto>> GetAsync(Guid projectId, CancellationToken cancellationToken, Guid? releaseVersionId = null)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (project is null)
        {
            return Result.Failure<AnalysisDto>(new DomainError(ErrorCodes.NotFound, "The project was not found."));
        }

        var build = await db.ReadStateAsync(project.Id, cancellationToken) ?? throw new BuildRunMissingException(project.Id);

        var currentId = await db.CurrentReleaseVersionIdAsync(projectId, cancellationToken);
        var versionId = releaseVersionId ?? currentId;
        var version = versionId is { } wanted
            ? await db.ReleaseVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == wanted && v.ProjectId == projectId, cancellationToken)
            : null;
        if (version is null)
        {
            return Result.Failure<AnalysisDto>(new DomainError(
                ErrorCodes.NotFound,
                releaseVersionId is null ? "The project was not found." : "The release version was not found in this project."));
        }

        var isCurrent = version.Id == currentId;

        var summary = await refinement.CodebaseSummaryAsync(projectId, version.Id, cancellationToken);
        var pinned = await compositions.ForVersionAsync(version, cancellationToken);
        var previous = await PreviousCompositionAsync(version, cancellationToken);
        var hasCode = !string.IsNullOrWhiteSpace(version.BaseCommitSha);
        if (version.StackSource == StackSource.Manual)
        {
            // D-V5-2: a manual (or no-stack) version shows only the summary; nothing to approve.
            return Result.Success(new AnalysisDto(
                version.Id, version.Version, build.Phase, version.StackSource, hasCode, version.BaseCommitSha, summary,
                null, null, [], [], false, "This version's stack wasn't inferred.", false, null, null,
                pinned.Composition is { } c ? StackMapping.ToDto(c) : null, previous, Deployment(null, pinned.Composition)));
        }

        var latest = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.ProjectId == projectId && a.ReleaseVersionId == version.Id && a.Type == SdlcArtifacts.StackProfile)
            .OrderByDescending(a => a.Version)
            .FirstOrDefaultAsync(cancellationToken);
        var lockedExists = latest is not null && (latest.Status == ArtifactStatus.Locked || await db.Artifacts.Sdlc().AsNoTracking().AnyAsync(
            a => a.ProjectId == projectId && a.ReleaseVersionId == version.Id && a.Type == SdlcArtifacts.StackProfile && a.Status == ArtifactStatus.Locked,
            cancellationToken));
        var parsed = latest is null ? null : StackProfile.Parse(latest.Content);
        var document = parsed is { IsSuccess: true } ok ? ok.Value.Document : null;
        var profile = latest is null
            ? null
            : new StackProfileViewDto(
                latest.Id,
                latest.Version,
                latest.Status,
                ArtifactRules.IntegrityOf(latest.Status, latest.Content, latest.ContentHash),
                ArtifactRules.IsAuthoredByAgent(latest.CreatedByUserId),
                latest.AgentRunId,
                latest.CreatedAt,
                parsed is { IsSuccess: true } p ? p.Value.Narrative : string.Empty,
                document is null ? null : StackProfileMapping.ToDto(document),
                parsed is { IsFailure: true } failed ? failed.Error!.Details : []);

        var blanks = document is null
            ? []
            : StackProfile.NeedsInput(document).Select(layer =>
            {
                var value = document.Layers.Get(layer);
                return new StackProfileBlankDto(
                    layer,
                    value.Status,
                    document.Questions.FirstOrDefault(q => q.Layer == layer)?.Text,
                    value.Technology,
                    [.. value.Candidates.Select(StackProfileMapping.ToDto)]);
            }).ToList();
        var unresolved = document is null ? [] : StackProfile.Unresolved(document);
        var (canApprove, blocked) = isCurrent
            ? ApproveState(build, latest, document, unresolved)
            : (false, $"This is version {version.Version}, not the project's current version; its profile is read-only here.");

        var repoHost = await stacks.RepoHostAsync(projectId, cancellationToken);
        var selection = document is null ? null : WithRepoHost(StackProfileMapping.ToRequest(document), repoHost);
        var suggested = await SuggestedAsync(projectId, version, cancellationToken);
        return Result.Success(new AnalysisDto(
            version.Id,
            version.Version,
            build.Phase,
            version.StackSource,
            hasCode,
            version.BaseCommitSha,
            summary,
            await RunAsync(projectId, version, cancellationToken),
            profile,
            blanks,
            unresolved,
            canApprove,
            blocked,
            isCurrent && build.Phase == Phase.Analysis && lockedExists && (pinned.Composition is not null || LockedGeneralist(latest, document)),
            suggested is null ? null : StackProfileMapping.ToDto(suggested),
            selection,
            pinned.Composition is { } composition ? StackMapping.ToDto(composition) : null,
            previous,
            Deployment(latest, pinned.Composition))
        {
            Recommendation = await RecommendationAsync(projectId, version.StackSource, document, repoHost is not null, cancellationToken),
        });
    }

    /// <summary>FR-644: the profile's recommendation with the connections read now; <c>null</c> without one or for another stack source.</summary>
    private async Task<StackAdviceDto?> RecommendationAsync(Guid projectId, StackSource? source, StackProfileDocument? document, bool hasRepoHost, CancellationToken cancellationToken) =>
        source == StackSource.Recommend && document is { Recommendation: not null } && catalogs.Catalog is { } catalog
            && StackAdviceView.Of(source, document, await connections.ConnectedAsync(projectId, cancellationToken), hasRepoHost) is { } view
            ? StackAdviceMapping.ToDto(view, catalog)
            : null;

    /// <summary>FR-645: how the current version's stack was asked for (<c>null</c>: no project or version).</summary>
    public async Task<StackSource?> SourceAsync(Guid projectId, CancellationToken cancellationToken) =>
        await db.StackSourceAsync(await db.CurrentReleaseVersionIdAsync(projectId, cancellationToken), cancellationToken);

    /// <summary>
    /// <c>POST /analysis/run</c> (FR-180 Retry, re-run; FR-645 ask again): queues the Stack Analyst, or the Stack Advisor for a
    /// version that asked for a recommendation; <paramref name="mode"/>, when given, must be the version's.
    /// <c>WRONG_PHASE</c> for another mode, or unless the project is in
    /// <c>analysis</c> on a version that infers its stack; <c>BUDGET_EXCEEDED</c> when the token budget is used up;
    /// <c>INVALID_STATE</c> while a Stack Analyst job is queued or running. <c>CONFLICT</c> on a concurrent start.
    /// </summary>
    public async Task<Result<StackAnalysisQueuedDto>> RunAsync(Guid projectId, StackSource? mode, string actor, CancellationToken cancellationToken)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (project is null)
        {
            return Result.Failure<StackAnalysisQueuedDto>(new DomainError(ErrorCodes.NotFound, "The project was not found."));
        }

        var build = await db.StateAsync(project, cancellationToken);

        var version = project.CurrentReleaseVersionId is { } versionId
            ? await db.ReleaseVersions.AsNoTracking().FirstOrDefaultAsync(v => v.Id == versionId, cancellationToken)
            : null;
        if (build.Phase != Phase.Analysis || version is not { StackSource: StackSource.Infer or StackSource.Recommend } || !ReleaseVersionRules.IsDevelopment(version.Status))
        {
            return Result.Failure<StackAnalysisQueuedDto>(new DomainError(
                ErrorCodes.WrongPhase,
                $"The stack is analysed only in the analysis phase of a version that infers its stack or asked for a recommendation; the project is in {build.Phase.ToWire()}."));
        }

        if (mode is { } wanted && wanted != version.StackSource)
        {
            return Result.Failure<StackAnalysisQueuedDto>(new DomainError(
                ErrorCodes.WrongPhase, $"This version's stack source is '{version.StackSource.ToWire()}', so it can't run in mode '{wanted.ToWire()}'."));
        }

        var agent = SdlcArtifactRules.StackProfileAgent(version.StackSource);
        var name = agent == SdlcAgents.StackAdvisor ? "Stack Advisor" : "Stack Analyst";
        var now = time.GetUtcNow();
        var budget = TokenBudget.CheckCanStart(project.TokenBudget, project.TokensUsed);
        if (budget.IsFailure)
        {
            // FR-26: refused up front; the event lets Owners be notified like a refused run.
            db.ChangeTracker.Clear();
            db.AddEvent(
                EventTypes.BudgetExceeded,
                projectId,
                new { agent, tokenBudget = project.TokenBudget, tokensUsed = project.TokensUsed },
                actor,
                now);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Failure<StackAnalysisQueuedDto>(budget.Error!);
        }

        if (await db.Jobs.AnyAsync(
                j => j.ProjectId == projectId && j.Type == SdlcJobTypes.StackAnalysis && (j.Status == JobStatus.Queued || j.Status == JobStatus.Running),
                cancellationToken))
        {
            return Result.Failure<StackAnalysisQueuedDto>(new DomainError(ErrorCodes.InvalidState, $"The {name} is already queued or running. Wait for it to finish."));
        }

        var job = jobs.Enqueue(SdlcJobTypes.StackAnalysis, new LifecycleJobPayload(projectId, build.Checkpoint, LifecycleJobPayload.UserRequested), projectId, now);
        project.UpdatedAt = now; // xmin: concurrent starts conflict instead of queueing two runs
        var saved = await LifecyclePersistence.SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return Result.Failure<StackAnalysisQueuedDto>(saved.Error!);
        }

        LogQueued(logger, projectId, name, job.Id);
        return Result.Success(new StackAnalysisQueuedDto(job.Id, LifecycleJobPayload.UserRequested, job.CreatedAt));
    }

    /// <summary>FR-181, FR-183: whether an Owner could approve now, and the reason as text when not.</summary>
    private static (bool CanApprove, string? Reason) ApproveState(BuildState build, Artifact? latest, StackProfileDocument? document, IReadOnlyList<string> unresolved)
    {
        if (latest is null)
        {
            return (false, "There is no stack profile yet.");
        }

        if (latest.Status != ArtifactStatus.Draft)
        {
            return (false, $"The latest profile (v{latest.Version}) is {latest.Status.ToWire()}, not a draft.");
        }

        if (build.Phase != Phase.Analysis)
        {
            return (false, $"The project is in {build.Phase.ToWire()}; the profile is decided during analysis.");
        }

        if (document is null)
        {
            return (false, "The profile can't be read. Edit it or run the analysis again.");
        }

        return unresolved.Count > 0 ? (false, $"Answer these before approving: {string.Join(", ", unresolved)}.") : (true, null);
    }

    private static bool LockedGeneralist(Artifact? latest, StackProfileDocument? document) =>
        latest is { Status: ArtifactStatus.Locked } && document is { Generalist: true };

    /// <summary>FR-184: deployment setup is offered once a locked profile pinned a composition with a host.</summary>
    private static AnalysisDeploymentDto Deployment(Artifact? latest, StackComposition? composition)
    {
        if (composition is null)
        {
            return new AnalysisDeploymentDto(false, latest is { Status: ArtifactStatus.Locked } ? "No stack was chosen, so there's nothing to deploy." : "Approve the stack profile first.");
        }

        var deploy = composition.Deploy;
        return deploy.FrontendHost is null && deploy.BackendHost is null && deploy.DatabaseHost is null
            ? new AnalysisDeploymentDto(false, "The stack has no hosts. Choose them in Settings → Stack.")
            : new AnalysisDeploymentDto(true, null);
    }

    private static StackCompositionRequest WithRepoHost(StackCompositionRequest request, StackVcsPick? repoHost) =>
        repoHost is null ? request : request with { Vcs = new StackVcsSelection { Pack = repoHost.Pack, InstanceId = repoHost.InstanceId, SelfManaged = repoHost.SelfManaged } };

    /// <summary>FR-186: the composition of the released version this one builds on (same commit), as the comparison.</summary>
    private async Task<StackCompositionDto?> PreviousCompositionAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(version.BaseCommitSha))
        {
            return null;
        }

        var json = await db.ReleaseVersions.AsNoTracking()
            .Where(v => v.ProjectId == version.ProjectId && v.Id != version.Id && v.MergeCommitSha == version.BaseCommitSha)
            .Where(v => v.Status == ReleaseVersionStatus.Released || v.Status == ReleaseVersionStatus.Imported)
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => v.StackComposition)
            .FirstOrDefaultAsync(cancellationToken);
        return StackCompositionJson.Deserialize(json) is { } previous ? StackMapping.ToDto(previous) : null;
    }

    /// <summary>The latest Stack Analyst job of the version and its run.</summary>
    private async Task<StackAnalysisRunDto?> RunAsync(Guid projectId, ReleaseVersion version, CancellationToken cancellationToken)
    {
        // Jobs carry no version: a version's are those queued from its creation until the project's next version.
        var next = await db.ReleaseVersions.AsNoTracking()
            .Where(v => v.ProjectId == projectId && v.Id != version.Id && v.CreatedAt > version.CreatedAt)
            .OrderBy(v => v.CreatedAt)
            .Select(v => (DateTimeOffset?)v.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        var job = await db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == projectId && j.Type == SdlcJobTypes.StackAnalysis && j.CreatedAt >= version.CreatedAt)
            .Where(j => next == null || j.CreatedAt < next)
            .OrderByDescending(j => j.CreatedAt)
            .ThenByDescending(j => j.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            return null;
        }

        var main = AgentRunRules.RunId(job.Id);
        var corrective = AgentRunRules.RunId(job.Id, AgentOutput.CorrectiveRunKey);
        var runs = await db.AgentRuns.AsNoTracking()
            .Where(r => r.Id == main || r.Id == corrective)
            .Select(AgentRunProjections.WithoutInput)
            .ToListAsync(cancellationToken);
        var run = runs.FirstOrDefault(r => r.Id == corrective) ?? runs.FirstOrDefault(r => r.Id == main);
        var draft = await db.Artifacts.Sdlc().AsNoTracking()
            .Where(a => a.ProjectId == projectId && a.Type == SdlcArtifacts.StackProfile && a.AgentRunId != null && (a.AgentRunId == main || a.AgentRunId == corrective))
            .Select(a => new { a.Id, a.Version })
            .FirstOrDefaultAsync(cancellationToken);
        var status = job.Status switch
        {
            JobStatus.Queued or JobStatus.Retried => StackAnalysisRunState.Queued,
            JobStatus.Running => StackAnalysisRunState.Running,
            JobStatus.Succeeded => StackAnalysisRunState.Succeeded,
            _ => StackAnalysisRunState.Failed,
        };
        if (run is { Status: AgentRunStatus.Failed or AgentRunStatus.Cancelled })
        {
            status = StackAnalysisRunState.Failed;
        }

        var error = status == StackAnalysisRunState.Failed ? run?.Error ?? job.LastError : null;
        var code = error?.Split(':', 2)[0] is { Length: > 0 } prefix && prefix.All(c => char.IsAsciiLetterUpper(c) || c == '_') ? prefix : null;
        var trigger = AgentJobTriggerWire.ToWire(ReadTrigger(job.Payload));
        return new StackAnalysisRunDto(
            job.Id,
            run?.Id,
            status,
            trigger,
            code,
            error,
            SdlcAgentRuns.ReadOutput(run?.Output)?.Warnings ?? [],
            draft?.Id,
            draft?.Version,
            job.CreatedAt,
            run?.CompletedAt ?? job.CompletedAt);
    }

    private static string ReadTrigger(string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            return json.RootElement.TryGetProperty("trigger", out var trigger) && trigger.ValueKind == JsonValueKind.String ? trigger.GetString()! : LifecycleJobPayload.UserRequested;
        }
        catch (JsonException)
        {
            return LifecycleJobPayload.UserRequested;
        }
    }

    /// <summary>
    /// FR-180 "Fill in manually": the detector's profile of the version's base commit, rebuilt from the latest
    /// <c>STACK_DETECTED</c> event the Stack Analyst recorded for it, or <c>null</c> before one exists.
    /// </summary>
    private async Task<StackProfileDocument?> SuggestedAsync(Guid projectId, ReleaseVersion version, CancellationToken cancellationToken)
    {
        var id = version.Id.ToString();
        var payload = await db.Events
            .FromSql($"SELECT * FROM events WHERE project_id = {projectId} AND type = {EventTypes.StackDetected} AND payload ->> 'releaseVersionId' = {id}")
            .AsNoTracking()
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => e.Payload)
            .FirstOrDefaultAsync(cancellationToken);
        var repoVcs = await stacks.RepoVcsAsync(projectId, cancellationToken);
        return payload is null
            ? StackProfile.FromDetection(null, repoVcs, version.BaseCommitSha)
            : StackProfile.FromDetection(ReadDetection(payload), repoVcs, version.BaseCommitSha);
    }

    private static StackDetection? ReadDetection(string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            static IReadOnlyList<string> Strings(JsonElement e, string name) =>
                e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                    ? [.. list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
                    : [];
            static string? Text(JsonElement e, string name) =>
                e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

            var suggestions = root.TryGetProperty("suggestions", out var s) && s.ValueKind == JsonValueKind.Array
                ? s.EnumerateArray()
                    .Where(x => Text(x, "choice") is not null && Text(x, "option") is not null)
                    .Select(x => new StackDetectedChoice(Text(x, "choice")!, Text(x, "option")!, Text(x, "path"), Text(x, "mode"), Strings(x, "evidence")))
                    .ToList()
                : [];
            var conflicts = root.TryGetProperty("conflictCandidates", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray()
                    .Where(x => Text(x, "choice") is not null && x.TryGetProperty("candidates", out _))
                    .Select(x => new StackDetectionConflict(
                        Text(x, "choice")!,
                        [.. x.GetProperty("candidates").EnumerateArray()
                            .Where(y => Text(y, "option") is not null)
                            .Select(y => new StackDetectionCandidate(Text(y, "option")!, Text(y, "path"), Strings(y, "evidence")))]))
                    .ToList()
                : [];
            return new StackDetection(suggestions, conflicts);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Project {ProjectId}: {Agent} queued (job {JobId})")]
    private static partial void LogQueued(ILogger logger, Guid projectId, string agent, Guid jobId);
}
