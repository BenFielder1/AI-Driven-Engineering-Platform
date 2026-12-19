using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Lifecycle;
using Tevrin.Api.Features.Stack;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Infrastructure.Stack;

namespace Tevrin.Api.Agents;

/// <summary>
/// Follow-up when every step of the current plan is completed (FR-36), called in the same unit of work as the last step's
/// completion and its <c>EXECUTION_COMPLETED</c> event (the caller saves): <see cref="Features.Git.GitCompletionHook"/>
/// queues the pull request job, which opens the PR and advances the project to review.
/// </summary>
public interface IExecutionCompletionHook
{
    Task OnExecutionCompletedAsync(TevrinDbContext db, Project project, Guid planArtifactId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// The <c>execution</c> job (FR-31–FR-37, §4.9): one step attempt of the current plan. Its queueing, continuation
/// (<see cref="ExecutionContinuationHook"/>) and end hook are unchanged; the attempt itself is the <c>execution</c> stage's
/// handler <see cref="SdlcExecutionStageHandler"/> (FR-319, D-0.7.0-43), run through the engine when the run's definition
/// declares it, else directly (<see cref="SdlcStageHandlerJob"/>).
/// </summary>
public sealed class ExecutionJobHandler(SdlcStageHandlerJob stages, SdlcExecutionStageHandler handler) : IJobHandler
{
    public Task HandleAsync(JobExecution job, CancellationToken cancellationToken) =>
        stages.RunAsync(job, handler, cancellationToken);

    /// <summary>The label of <see cref="ReplySpec"/>: a step's code, not an artifact type.</summary>
    public const string StepCodeLabel = "step code";

    /// <summary>
    /// FR-318, FR-319: the Code Generator's reply is accepted as sent, as 0.6.1's runner had no check for it: the Guardian
    /// judges it afterwards (an unreadable reply rejects the step, never the run), so there is no corrective re-run and
    /// nothing is stored by the run. The type is only the spec's label (the run stores no artifact, so it never names a
    /// draft): the step's code isn't an artifact. The corrective builder is unreachable, because every reply is accepted;
    /// it throws rather than invent a re-run 0.6.1 never made.
    /// </summary>
    public static readonly ArtifactAgentSpec ReplySpec = new(
        StepCodeLabel,
        text => Result.Success(text),
        (_, error) => throw new JobFailedException($"The code generator's reply has no corrective re-run ({error.Code}).", transient: false, error.Code))
    {
        StoresDraft = false,
        LogsRejection = true,
    };
}

/// <summary>
/// One step attempt of the current plan (FR-31–FR-35, §4.9). Each execution job runs at most one attempt; when it
/// succeeds, <see cref="ExecutionContinuationHook"/> queues the next job in the same transaction, unless execution is
/// paused (FR-37) or nothing is runnable.
/// <list type="number">
/// <item>Pick the step: one left <c>in_progress</c> (an interrupted attempt continues, even when paused: the running step
/// finishes), else — unless paused, blocked or out of budget — the next step (<see cref="StepRules.NextStep"/>).</item>
/// <item>Prepare the working copy (FR-35) and look for the step's commit, then start a picked step as a new attempt
/// (<c>STEP_STARTED</c>), so a preparation failure never leaves a step in progress. If the step's commit already exists on
/// the branch (a redelivery after the commit, D17), complete the step from it without calling the agent, with the Guardian's
/// warnings for the committed files.</item>
/// <item>Run the Code Generator with the project request, spec, plan with step statuses, project rules, the declared files'
/// current content and, on a retry, the previous violations as feedback. The run id derives from the job and attempt, so a
/// redelivered job reuses a succeeded run instead of calling the provider again.</item>
/// <item>The Guardian checks the reply (§4.6, all checks). Accepted: write and commit the files (FR-34), publish the branch
/// (a failed push is recorded as <c>GIT_PUSH_FAILED</c>, never undoes the step), record branch, SHA and manifest,
/// <c>STEP_COMPLETED</c> (warnings kept on the step); the last step also writes
/// <c>EXECUTION_COMPLETED</c> and calls <see cref="IExecutionCompletionHook"/>. Rejected: <c>STEP_REJECTED</c> with every
/// violation; the fourth rejection blocks the step (<c>STEP_BLOCKED</c>) and raises an escalation gate (FR-33).</item>
/// </list>
/// FR-121, FR-125: with a stack composition each step runs as its specialist (<see cref="AgentRunRequest.SpecialistAgentKey"/>)
/// with its resolved pack skills (<see cref="StackPrompt"/>; the run records <c>agent_key</c>, <c>packs</c> and
/// <c>catalog_version</c>), and the Guardian adds the packs' protected paths, every data pack's base-commit migrations being
/// immutable. A <c>generalist</c> step (an optimisation plan) runs the base prompt. §4.23, FR-129: a step of a plan locked
/// before the upgrade that still names a 0.2.0 agent key runs as its mapped specialist (<see cref="LegacyPresets.MapInPlay"/>);
/// the step keeps the 0.2.0 key in <c>legacy_agent_key</c>, which its runs report as <c>legacyAgentKey</c>.
/// FR-318, FR-319: the Code Generator runs on the engine runner (<see cref="SdlcAgentStageJob"/>), bound on <c>execution</c>
/// (D-0.7.0-42); the step loop, commits, pushes and step statuses stay here, as the <c>execution</c> stage's handler
/// <c>sdlc.execution</c> (D-0.7.0-43), which <see cref="ExecutionJobHandler"/> runs through the engine. It logs as the job
/// handler did (category <see cref="ExecutionJobHandler"/>).
/// </summary>
public sealed partial class SdlcExecutionStageHandler(
    TevrinDbContext db,
    SdlcAgentStageJob agentJob,
    AgentJobInputs inputs,
    WorkingCopyPreparer preparer,
    IWorkingCopies workingCopies,
    LifecycleWriter writer,
    IExecutionCompletionHook completion,
    VersionStackLoader stacks,
    IStackCatalog catalog,
    Features.Git.CommitCredit commitCredit,
    TimeProvider time,
    ILogger<ExecutionJobHandler> logger) : SdlcJobStageHandler
{
    public override string Name => SdlcStageHandlerNames.Execution;

    public override async Task RunJobAsync(JobExecution job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        var payload = Payload(job);
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == payload.ProjectId, cancellationToken);
        if (project is null || (await db.ReadStateAsync(project.Id, cancellationToken))?.Phase != Phase.Execution)
        {
            LogSkipped(logger, "the project is gone or not in execution");
            return;
        }

        if (await ExecutionQueries.CurrentPlanIdAsync(db, project.Id, cancellationToken) is not { } planId)
        {
            LogSkipped(logger, "there is no current plan");
            return;
        }

        var steps = await ExecutionQueries.CurrentStepsAsync(db, planId, track: true, cancellationToken);
        var step = steps.FirstOrDefault(s => s.Status == StepStatus.InProgress);
        var resuming = step is not null;
        step ??= await NextStepAsync(project, steps, cancellationToken);
        if (step is null)
        {
            await CompleteIfAllDoneAsync(project.Id, planId, steps, cancellationToken);
            return;
        }

        using var scope = logger.BeginScope(new Dictionary<string, object?> { ["StepId"] = step.Id, ["StepNumber"] = step.StepNumber });

        // Prepare the working copy and look for the step's commit before the step is marked in progress: a preparation
        // failure then retries (or dead-letters) the job without leaving a step in progress.
        var prepared = await preparer.PrepareAsync(project.Id, cancellationToken);
        if (prepared.IsFailure)
        {
            // FR-136: an unbound GitLab project (GIT_NOT_CONNECTED) needs an Owner to re-bind; retrying can't help.
            throw new JobFailedException(prepared.Error!.Message, transient: prepared.Error.Code != ErrorCodes.GitNotConnected, prepared.Error.Code);
        }

        var working = prepared.Value;
        var version = (await stacks.CurrentAsync(project.Id, cancellationToken)).ThrowIfUnresolvable();
        var legacyWarning = MapLegacyAgent(step, version);
        var existing = await Git(() => workingCopies.FindStepCommitAsync(project.Id, working.Branch, step.Id, cancellationToken));
        if (!resuming && !await BeginAttemptAsync(project, step, cancellationToken))
        {
            return;
        }

        if (existing is not null)
        {
            // D17 redelivery: the warnings are those of the committed files, not of an earlier rejected attempt.
            LogAlreadyCommitted(logger, existing.Sha);
            var committed = existing.Files.Select(f => new ProducedFile(f.Path, f.Content)).ToList();
            var check = ExecutionGuardian.Validate(new GuardianInput(step.StepNumber, step.StepNumber, [.. steps.Select(ExecutionQueries.ToState)], committed, project.MaxFilesPerStep, version.ExistsOnBase, version.Stack));
            var runId = await StepAttemptRecorder.AttemptRunIdAsync(db, job.Id, step, cancellationToken);
            await CompleteAsync(project.Id, planId, step, steps, existing, [.. check.Warnings], working, runId, cancellationToken);
            return;
        }

        var request = await RequestAsync(job, project, planId, step, steps, cancellationToken);
        var outcome = await agentJob.RunReplyAsync(
            request with
            {
                Stack = version.Stack,
                LegacyAgentKey = step.LegacyAgentKey,
                Warnings = legacyWarning is null ? request.Warnings : [.. request.Warnings, AgentRunWarnings.LegacyAgentMapped],
            },
            ExecutionJobHandler.ReplySpec,
            JobTriggers.StageEntered,
            cancellationToken);
        var reply = CodeGeneration.Parse(outcome.Text);
        var buildFix = step.Origin == StepOrigin.BuildFix;
        var previous = buildFix && reply.IsSuccess ? await PreviousContentAsync(project.Id, reply.Value.Files, cancellationToken) : null;
        var result = reply.IsSuccess
            ? ExecutionGuardian.Validate(new GuardianInput(step.StepNumber, reply.Value.StepNumber, [.. steps.Select(ExecutionQueries.ToState)], reply.Value.Files, project.MaxFilesPerStep, version.ExistsOnBase, version.Stack)
            {
                // FR-257: a build-fix step may not hide errors, compared with each file's content before the step.
                BuildFix = buildFix,
                PreviousContent = previous is null ? null : path => previous.GetValueOrDefault(PathRules.Normalize(path)),
            })
            : new GuardianResult([CodeGeneration.UnreadableViolation(reply.Error!)]);
        if (!result.Accepted)
        {
            await RejectAsync(project.Id, step, result, outcome.RunId, cancellationToken);
            return;
        }

        var coAuthor = await commitCredit.ForStepAsync(project.Id, planId, cancellationToken);
        var message = CodeGeneration.CommitMessage(step.StepNumber, step.Title, reply.Value.Files.Select(f => f.Path), step.Id, coAuthor);
        var normalised = reply.Value.Files.Select(f => new ProducedFile(PathRules.Normalize(f.Path), f.Content)).ToList();
        var commit = await Git(() => workingCopies.CommitStepAsync(project.Id, working.Branch, step.Id, normalised, message, cancellationToken));
        await CompleteAsync(project.Id, planId, step, steps, commit!, [.. result.Warnings], working, outcome.RunId, cancellationToken);
    }

    /// <summary>
    /// FR-257: the working copy's content of the produced files before the step (missing or unreadable files are absent, so
    /// they count as new), by normalised path.
    /// </summary>
    private async Task<Dictionary<string, string?>> PreviousContentAsync(Guid projectId, IReadOnlyList<ProducedFile> files, CancellationToken cancellationToken)
    {
        var paths = files.Select(f => PathRules.Normalize(f.Path)).Where(p => p.Length > 0 && !PathRules.IsUnsafe(p)).Distinct(StringComparer.Ordinal).ToList();
        var read = await Git(() => workingCopies.ReadAsync(projectId, paths, cancellationToken)) ?? [];
        return read.Where(f => f.State == WorkingFileState.Present)
            .GroupBy(f => PathRules.Normalize(f.Path), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Content, StringComparer.Ordinal);
    }

    /// <summary>
    /// §4.23: a step whose agent isn't a specialist of the version's stack but is (or was, <c>legacy_agent_key</c>) a 0.2.0 agent
    /// key is pointed at its mapped specialist: <c>agent_key</c> becomes the 0.4.0 key and <c>legacy_agent_key</c> keeps the 0.2.0
    /// one (saved with the step's attempt). The mapping's warning (ambiguous or not in the stack), or <c>null</c>.
    /// </summary>
    private string? MapLegacyAgent(ExecutionStep step, VersionStackContext version)
    {
        if (version.Stack is not { } stack || step.AgentKey is null || step.AgentKey == PlanAgents.Generalist)
        {
            return null;
        }

        var map = version.Legacy?.Map ?? catalog.Catalog?.Legacy;
        if (stack.Specialist(step.AgentKey) is not null)
        {
            // Migrated by RetirePresets (agent_key already 0.4.0): re-derive the "devops step with mixed files" warning.
            return step.LegacyAgentKey is { } migrated ? map?.Map(migrated, step.DeclaredFiles.Select(f => f.Path))?.Warning : null;
        }

        if (map?.MapInPlay(step.LegacyAgentKey ?? step.AgentKey, step.DeclaredFiles.Select(f => f.Path), stack.AgentKeys) is not { } mapped)
        {
            return null;
        }

        LogLegacyAgentMapped(logger, step.StepNumber, mapped.LegacyAgentKey, mapped.AgentKey);
        step.LegacyAgentKey = mapped.LegacyAgentKey;
        step.AgentKey = mapped.AgentKey;
        if (mapped.Warning is { } warning)
        {
            LogLegacyAgentWarning(logger, step.StepNumber, warning);
        }

        return mapped.Warning;
    }

    /// <summary>The next step to start, or <c>null</c> when paused, blocked, out of budget or nothing is runnable.</summary>
    private async Task<ExecutionStep?> NextStepAsync(Project project, List<ExecutionStep> steps, CancellationToken cancellationToken)
    {
        if (project.ExecutionPaused)
        {
            LogSkipped(logger, "execution is paused");
            return null;
        }

        var states = steps.Select(ExecutionQueries.ToState).ToList();
        if (!ExecutionRules.HasWork(states) || StepRules.NextStep(states) is not { } number)
        {
            LogSkipped(logger, "no step is runnable");
            return null;
        }

        var now = time.GetUtcNow();
        if (TokenBudget.IsExhausted(project.TokenBudget, project.TokensUsed))
        {
            // FR-26: refuse before the step starts, so it isn't left in progress.
            db.AddEvent(
                EventTypes.BudgetExceeded,
                project.Id,
                new { agent = SdlcAgents.CodeGenerator, tokenBudget = project.TokenBudget, tokensUsed = project.TokensUsed, stepNumber = number },
                SystemActor.Name,
                now);
            await db.SaveChangesAsync(cancellationToken);
            LogSkipped(logger, "the token budget is used up");
            return null;
        }

        return steps.Single(s => s.StepNumber == number);
    }

    /// <summary>
    /// Nothing to run and every step of the current plan is completed (e.g. execution re-entered for a plan whose steps all
    /// ran): run the completion follow-up (FR-36, the pull request job that advances to review) so the project is never left
    /// in execution with no job. The pull request job is queued at most once and skips a superseded plan.
    /// </summary>
    private async Task CompleteIfAllDoneAsync(Guid projectId, Guid planId, List<ExecutionStep> steps, CancellationToken cancellationToken)
    {
        if (!ExecutionRules.AllCompleted([.. steps.Select(s => s.Status)]))
        {
            return;
        }

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (project is null || (await db.FindStateAsync(project.Id, cancellationToken))?.Phase != Phase.Execution)
        {
            return;
        }

        await completion.OnExecutionCompletedAsync(db, project, planId, time.GetUtcNow(), cancellationToken);
        await SaveStepAsync(cancellationToken);
        LogExecutionCompleted(logger, steps.Count);
    }

    /// <summary>Starts a new attempt of <paramref name="step"/> (<c>STEP_STARTED</c>); <c>false</c> if it can't start.</summary>
    private async Task<bool> BeginAttemptAsync(Project project, ExecutionStep step, CancellationToken cancellationToken)
    {
        var begun = StepRules.BeginAttempt(step.Status, step.Attempt);
        if (begun.IsFailure)
        {
            return false;
        }

        var now = time.GetUtcNow();
        step.Status = StepStatus.InProgress;
        step.Attempt = begun.Value.Attempt;
        step.StartedAt = now;
        step.CompletedAt = null;
        db.AddEvent(
            EventTypes.StepStarted,
            project.Id,
            new { stepId = step.Id, stepNumber = step.StepNumber, title = step.Title, attempt = step.Attempt, planArtifactId = step.PlanArtifactId },
            SystemActor.Name,
            now);
        await SaveStepAsync(cancellationToken);
        LogStepStarted(logger, step.StepNumber, step.Attempt);
        return true;
    }

    private async Task<AgentRunRequest> RequestAsync(
        JobExecution job, Project project, Guid planId, ExecutionStep step, List<ExecutionStep> steps, CancellationToken cancellationToken)
    {
        var projectRequest = await inputs.CurrentAsync(project.Id, SdlcArtifacts.ProjectRequest, cancellationToken);
        var spec = await inputs.CurrentAsync(project.Id, SdlcArtifacts.TechnicalSpecification, cancellationToken);
        var summary = await inputs.CurrentAsync(project.Id, SdlcArtifacts.CodebaseSummary, cancellationToken);
        var plan = await db.Artifacts.Sdlc().AsNoTracking().FirstAsync(a => a.Id == planId, cancellationToken);
        var files = await Git(() => workingCopies.ReadAsync(project.Id, step.DeclaredFiles.Select(f => f.Path), cancellationToken));
        var rules = await Git(() => workingCopies.ReadRulesAsync(project.Id, cancellationToken));
        var planView = CodeGeneration.PlanWithStatuses(steps.Select(s => new PlanStepView(s.StepNumber, s.Title, s.Task, s.Status, s.DeclaredFiles, s.Dependencies)));
        return new AgentRunRequest
        {
            ProjectId = project.Id,
            Agent = SdlcAgents.CodeGenerator,
            Job = job,
            StepId = step.Id,
            RunKey = StepAttemptRecorder.RunKey(step.Id, step.Attempt),

            // FR-121: the step runs as its specialist (with a composition that has the step's agent).
            SpecialistAgentKey = step.AgentKey,
            Inputs = new Dictionary<string, string?>
            {
                ["PROJECT_REQUEST"] = projectRequest?.Content,
                ["TECHNICAL_SPECIFICATION"] = spec?.Content,
                ["IMPLEMENTATION_PLAN"] = planView,
                ["CODEBASE_SUMMARY"] = summary?.Content,
                ["PROJECT_RULES"] = CodeGeneration.ProjectRules(project.MaxFilesPerStep, rules),
                ["MAX_FILES_PER_STEP"] = project.MaxFilesPerStep.ToString(CultureInfo.InvariantCulture),
                ["STEP_NUMBER"] = step.StepNumber.ToString(CultureInfo.InvariantCulture),
                ["STEP_TITLE"] = step.Title,
                ["STEP_TASK"] = step.Task,
                ["DECLARED_FILES"] = CodeGeneration.DeclaredFiles(step.DeclaredFiles),
                ["STEP_USER_INSTRUCTIONS"] = step.UserInstructions,
                ["EXISTING_CODE"] = CodeGeneration.ExistingCode(files!),
            },
            InputArtifacts = [.. new[] { projectRequest, spec, plan, summary }.OfType<Artifact>().Select(AgentJobInputs.Ref)],
            UserFeedback = CodeGeneration.RetryFeedback(step.Violations),

            // FR-71: the code generator reads the project branch's working tree through the repo tools.
            Repo = RepoScope.WorkingTree,
        };
    }

    private async Task CompleteAsync(
        Guid projectId,
        Guid planId,
        ExecutionStep step,
        List<ExecutionStep> steps,
        StepCommitResult commit,
        List<GuardianViolation> warnings,
        PreparedWorkingCopy working,
        Guid? agentRunId,
        CancellationToken cancellationToken)
    {
        // FR-34: push after the commit (GitHub). A failed push doesn't undo the step: the commit is on the project branch,
        // the next step's push or the pull request job pushes it again, and GIT_PUSH_FAILED tells the users why.
        var published = await working.Provider.PublishBranchAsync(working.Connection, working.Branch, working.Token, cancellationToken);
        var completed = StepRules.Complete(step.Status);
        if (completed.IsFailure || !completed.Value.Changed)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (!published.Ok)
        {
            LogPushFailed(logger, step.StepNumber, published.Transient);
            db.AddEvent(
                EventTypes.GitPushFailed,
                projectId,
                new { stepId = step.Id, stepNumber = step.StepNumber, branch = working.Branch, reason = published.Reason, transient = published.Transient },
                SystemActor.Name,
                now);
        }

        step.Status = StepStatus.Completed;
        step.CommitSha = commit.Sha;
        step.BranchName = working.Branch;
        step.FileManifest = CodeGeneration.Manifest(commit.Files.Select(f => new ProducedFile(f.Path, f.Content)), step.DeclaredFiles);
        step.Violations = warnings.Count == 0 ? null : warnings;
        step.CompletedAt = now;
        await StepAttemptRecorder.RecordAsync(db, step, StepAttemptOutcome.Accepted, agentRunId, [], warnings, step.FileManifest, now, cancellationToken);
        db.AddEvent(
            EventTypes.StepCompleted,
            projectId,
            new
            {
                stepId = step.Id,
                stepNumber = step.StepNumber,
                attempt = step.Attempt,
                branch = working.Branch,
                commitSha = commit.Sha,
                pushed = published.Ok,
                fileCount = step.FileManifest.Count,
                warningCount = warnings.Count,
            },
            SystemActor.Name,
            now);

        if (ExecutionRules.AllCompleted([.. steps.Select(s => s.Status)]))
        {
            db.AddEvent(
                EventTypes.ExecutionCompleted,
                projectId,
                new { planArtifactId = planId, stepCount = steps.Count, branch = working.Branch, commitSha = commit.Sha },
                SystemActor.Name,
                now);
            var project = await db.Projects.FirstAsync(p => p.Id == projectId, cancellationToken);
            await completion.OnExecutionCompletedAsync(db, project, planId, now, cancellationToken);
            LogExecutionCompleted(logger, steps.Count);
        }

        await SaveStepAsync(cancellationToken);
        LogStepCompleted(logger, step.StepNumber, commit.Sha, warnings.Count);
    }

    private async Task RejectAsync(Guid projectId, ExecutionStep step, GuardianResult result, Guid agentRunId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var outcome = StepRules.OnRejected(step.Attempt);
        step.Status = outcome.NewStatus;
        step.Violations = result.Violations;
        await StepAttemptRecorder.RecordAsync(db, step, StepAttemptOutcome.Rejected, agentRunId, result.Errors, result.Warnings, [], now, cancellationToken);
        db.AddEvent(
            EventTypes.StepRejected,
            projectId,
            new
            {
                stepId = step.Id,
                stepNumber = step.StepNumber,
                attempt = step.Attempt,
                retry = outcome.Retry,
                codes = result.Errors.Select(v => v.Code).Distinct(StringComparer.Ordinal).ToList(),
                errorCount = result.Errors.Count(),
                warningCount = result.Warnings.Count(),
            },
            SystemActor.Name,
            now);

        if (outcome.Escalate)
        {
            db.AddEvent(
                EventTypes.StepBlocked,
                projectId,
                new { stepId = step.Id, stepNumber = step.StepNumber, attempt = step.Attempt },
                SystemActor.Name,
                now);
            var escalationPending = await db.ApprovalGates.Sdlc().AnyAsync(
                g => g.ProjectId == projectId && g.Type == EngineGates.Escalation && g.Status == GateStatus.Pending,
                cancellationToken);
            if (!escalationPending)
            {
                // Read now: the run's token count changed the project row since the job started.
                var project = await db.Projects.FirstAsync(p => p.Id == projectId, cancellationToken);
                writer.AddGate(
                    project, await db.StateAsync(project, cancellationToken),
                    EngineGates.Escalation,
                    null,
                    SystemActor.Name,
                    now,
                    $"Step {step.StepNumber.ToString(CultureInfo.InvariantCulture)} was rejected {step.Attempt.ToString(CultureInfo.InvariantCulture)} times and is blocked.",
                    step);
            }
        }

        await SaveStepAsync(cancellationToken);
        LogStepRejected(logger, step.StepNumber, step.Attempt, outcome.NewStatus, result.Errors.Count());
    }

    /// <summary>A concurrent change (rollback, cascade, a pause racing the project row) retries the job, which re-reads.</summary>
    private async Task SaveStepAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            throw new JobFailedException($"The step collided with a concurrent change: {ex.GetType().Name}.", transient: true, ErrorCodes.Conflict);
        }
    }

    /// <summary>Git and working-copy failures retry the job (a lock or I/O hiccup); an unsafe working copy fails it.</summary>
    private static async Task<T?> Git<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        catch (GitCommandException ex)
        {
            throw new JobFailedException(ex.Message, transient: true);
        }
        catch (WorkingCopyException ex)
        {
            throw new JobFailedException(ex.Message, transient: false);
        }
        catch (IOException ex)
        {
            throw new JobFailedException($"Working copy I/O failed: {ex.GetType().Name}.", transient: true);
        }
    }

    private static ExecutionJobPayload Payload(JobExecution job)
    {
        try
        {
            return TevrinJson.Deserialize<ExecutionJobPayload>(job.Payload);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new JobFailedException($"The execution job payload can't be read: {ex.Message}", transient: false, ErrorCodes.Validation);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepNumber} names the 0.2.0 agent {LegacyAgentKey}; it runs as {AgentKey} (SPEC 4.23)")]
    private static partial void LogLegacyAgentMapped(ILogger logger, int stepNumber, string legacyAgentKey, string agentKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Step {StepNumber}: {Warning}")]
    private static partial void LogLegacyAgentWarning(ILogger logger, int stepNumber, string warning);

    [LoggerMessage(Level = LogLevel.Information, Message = "Execution job did nothing: {Reason}")]
    private static partial void LogSkipped(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepNumber} started (attempt {Attempt})")]
    private static partial void LogStepStarted(ILogger logger, int stepNumber, int attempt);

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepNumber} completed as commit {Sha} ({WarningCount} warnings)")]
    private static partial void LogStepCompleted(ILogger logger, int stepNumber, string sha, int warningCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Step {StepNumber} attempt {Attempt} rejected by the Guardian with {ErrorCount} errors; now {Status}")]
    private static partial void LogStepRejected(ILogger logger, int stepNumber, int attempt, StepStatus status, int errorCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Step {StepNumber} is committed but the branch could not be pushed (transient {Transient}); it is pushed again later")]
    private static partial void LogPushFailed(ILogger logger, int stepNumber, bool transient);

    [LoggerMessage(Level = LogLevel.Information, Message = "The step's commit {Sha} already exists; completing the step from it")]
    private static partial void LogAlreadyCommitted(ILogger logger, string sha);

    [LoggerMessage(Level = LogLevel.Information, Message = "Execution completed: all {StepCount} steps of the current plan are completed")]
    private static partial void LogExecutionCompleted(ILogger logger, int stepCount);
}

/// <summary>
/// §4.9: when an execution job succeeds, queue the next one in the same transaction — unless the project left execution,
/// is paused (FR-37) or has nothing runnable (all completed, or a step is blocked).
/// </summary>
public sealed class ExecutionContinuationHook(JobEnqueuer jobs) : IJobSucceededHook
{
    public async Task OnJobSucceededAsync(IEngineDbContext engineDb, JobExecution job, CancellationToken cancellationToken)
    {
        var db = engineDb.AsTevrin();
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(job);
        if (job.Type != SdlcJobTypes.Execution || job.ProjectId is not { } projectId)
        {
            return;
        }

        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new { p.ExecutionPaused })
            .FirstOrDefaultAsync(cancellationToken);
        if (project is null || (await db.ReadStateAsync(projectId, cancellationToken))?.Phase != Phase.Execution
            || await ExecutionQueries.CurrentPlanIdAsync(db, projectId, cancellationToken) is not { } planId)
        {
            return;
        }

        var steps = await ExecutionQueries.CurrentStepsAsync(db, planId, track: false, cancellationToken);
        if (ExecutionRules.ShouldContinue([.. steps.Select(ExecutionQueries.ToState)], project.ExecutionPaused))
        {
            await jobs.EnqueueAsync(SdlcJobTypes.Execution, new ExecutionJobPayload(projectId, ExecutionJobPayload.Continue), projectId, cancellationToken);
        }
    }
}

/// <summary>
/// An execution job that ends without succeeding (dead-lettered by the handler or the lease reaper, or failed permanently)
/// must not leave its step <c>in_progress</c>: that would stop execution and refuse every rollback (<c>ROLLBACK_BLOCKED</c>)
/// forever. The step's attempt is over, so it becomes <c>rejected</c> with its attempt count kept
/// (<see cref="StepRules.AbandonAttempt"/>) and a <c>STEP_REJECTED</c> event (<c>interrupted: true</c>); starting execution
/// again retries it. Nothing changes while another execution job of the project is still running (§4.9: one at a time).
/// </summary>
public sealed partial class ExecutionJobEndedHook(TimeProvider time, ILogger<ExecutionJobEndedHook> logger) : IJobEndedHook
{
    public async Task OnJobEndedAsync(IEngineDbContext engineDb, JobEnded job, CancellationToken cancellationToken)
    {
        var db = engineDb.AsTevrin();
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(job);
        if (job.JobType != SdlcJobTypes.Execution || job.ProjectId is not { } projectId)
        {
            return;
        }

        var otherRunning = await db.Jobs.AsNoTracking().AnyAsync(
            j => j.ProjectId == projectId && j.Type == SdlcJobTypes.Execution && j.Status == JobStatus.Running && j.Id != job.JobId,
            cancellationToken);
        if (otherRunning)
        {
            return;
        }

        var steps = await db.ExecutionSteps
            .Where(s => s.ProjectId == projectId && s.Status == StepStatus.InProgress)
            .ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        foreach (var step in steps)
        {
            var change = StepRules.AbandonAttempt(step.Status);
            if (!change.Changed)
            {
                continue;
            }

            step.Status = change.NewStatus;

            // D-V2-14: the interrupted attempt is recorded as an error (with its run, when the provider was called).
            var runId = await StepAttemptRecorder.AttemptRunIdAsync(db, job.JobId, step, cancellationToken);
            await StepAttemptRecorder.RecordAsync(db, step, StepAttemptOutcome.Error, runId, [], [], [], now, cancellationToken, keepExisting: true);
            db.AddEvent(
                EventTypes.StepRejected,
                projectId,
                new
                {
                    stepId = step.Id,
                    stepNumber = step.StepNumber,
                    attempt = step.Attempt,
                    retry = true,
                    interrupted = true,
                    deadLettered = job.DeadLettered,
                    codes = Array.Empty<string>(),
                    errorCount = 0,
                    warningCount = 0,
                },
                SystemActor.Name,
                now);
            LogAbandoned(logger, step.StepNumber, step.Attempt, job.JobId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Step {StepNumber} attempt {Attempt} was abandoned because execution job {JobId} ended; the step is rejected and will be retried")]
    private static partial void LogAbandoned(ILogger logger, int stepNumber, int attempt, Guid jobId);
}

public static class ExecutionJobServiceCollectionExtensions
{
    /// <summary>The execution runner (FR-31–FR-37): job handler, continuation and the endpoints' services (the completion hook is registered by <c>AddPullRequests</c>).</summary>
    public static IServiceCollection AddExecution(this IServiceCollection services)
    {
        services.AddScoped<WorkingCopyPreparer>();
        services.AddScoped<ExecutionService>();
        services.AddScoped<ExecutionRunReader>();
        services.AddScoped<IJobSucceededHook, ExecutionContinuationHook>();
        services.AddScoped<IJobEndedHook, ExecutionJobEndedHook>();
        return services;
    }
}
