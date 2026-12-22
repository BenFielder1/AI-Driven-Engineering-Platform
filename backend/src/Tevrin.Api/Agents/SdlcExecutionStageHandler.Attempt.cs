using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Execution;
using Tevrin.Api.Features.Stack;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.RepoTools;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.RepoTools;

namespace Tevrin.Api.Agents;

/// <summary>
/// FR-628–FR-633, §4.136: one attempt of a step. It works in the step's own checkout (<see cref="IStepCheckouts"/>), never in
/// the project's working copy, and holds no project lock while the agent works: everything about the attempt is in
/// <see cref="StepAttempt"/>.
/// <list type="number">
/// <item>Open the checkout: from the step's checkpoint (an interrupted attempt, or a retry before the last one), else clean
/// from the project branch (<see cref="StepRules.StartPoint"/>).</item>
/// <item>Run a conversation with the step pack and the edit tools. The edits are saved as a checkpoint after every turn that
/// changed a file. A limit with work left starts a continuation in the same attempt with the agent's hand-off, until they are
/// used up (<see cref="ContinuationRules"/>).</item>
/// <item>The Guardian checks the difference between the checkout and the commit it started from.</item>
/// <item>Accepted: the change joins the project branch as one commit. Rejected: the edits stay for the retry.</item>
/// </list>
/// A model without tools answers with whole files (<see cref="StepConversation.FallbackInstruction"/>), which are written
/// into the checkout.
/// </summary>
public sealed partial class SdlcExecutionStageHandler
{
    private const string StepChangedMessage = "The step changed while its agent worked.";

    private const int MaxPreviousContentBytes = RepoToolLimits.MaxEditableFileBytes;

    /// <summary>The attempt in progress: what the job read, and nothing shared with another step.</summary>
    private sealed record StepAttempt(
        JobExecution Job,
        Project Project,
        Guid PlanId,
        ExecutionStep Step,
        List<ExecutionStep> Steps,
        PreparedWorkingCopy Working,
        VersionStackContext Version,
        string? LegacyWarning,
        bool NewAttempt);

    private async Task RunAttemptAsync(StepAttempt attempt, CancellationToken cancellationToken)
    {
        try
        {
            await RunConversationsAsync(attempt, cancellationToken);
        }
        catch (JobFailedException ex) when (ex.ErrorCode == ErrorCodes.Conflict)
        {
            // The step was invalidated or requeued while its agent worked (a cascade, a rollback): its edits go with it.
            if (!await db.ExecutionSteps.AsNoTracking().AnyAsync(s => s.Id == attempt.Step.Id && s.Status == StepStatus.InProgress, CancellationToken.None))
            {
                await stepEdits.DropAsync(attempt.Project.Id, attempt.Step.Id);
            }

            throw;
        }
    }

    /// <summary>
    /// A conversation's outcome, the files it edited and how many of its edits succeeded. <see cref="Reused"/>: its run was
    /// stored by an earlier delivery of the job, so no agent worked and nothing was edited now.
    /// </summary>
    private sealed record Conversation(AgentRunOutcome Outcome, IReadOnlyList<string> Edited, int SuccessfulEdits, bool Reused);

    private async Task RunConversationsAsync(StepAttempt attempt, CancellationToken cancellationToken)
    {
        var (step, project) = (attempt.Step, attempt.Project);
        var checkout = await OpenCheckoutAsync(attempt, cancellationToken);
        var material = (await Git(() => packs.LoadAsync(project, attempt.PlanId, attempt.Steps, cancellationToken)))!;
        var limits = limitOptions.Value.Execution.ToLimits(project.MaxStepToolCalls);
        var newAttempt = attempt.NewAttempt;
        var redo = await StepAttemptRecorder.CurrentRedoAsync(db, attempt.Job.Id, step, cancellationToken);
        var liveEdits = 0;
        while (true)
        {
            // FR-633: the findings say what became of the rejected edits; only an attempt that starts clean had them removed.
            var feedback = CodeGeneration.RetryFeedback(step.Violations, StepRules.StartPoint(new StepAttemptStart(step.Attempt, newAttempt), step.CheckpointRef is not null));
            var conversation = await ConverseAsync(attempt, checkout, material, limits, feedback, redo, cancellationToken);
            var outcome = conversation.Outcome;
            var fallback = outcome.Warnings.Contains(LlmToolLoop.ToolsUnsupportedWarning)
                ? await WriteFallbackAsync(attempt, checkout, outcome.Text, cancellationToken)
                : null;

            // FR-632: the checkpoint names the run it completes. One left by a failed save doesn't, and then the stored run is not used.
            var savedAtEnd = !conversation.Reused || fallback is not null || checkout.FinishedRun == outcome.RunId;
            var checkpoint = await Git(() => checkouts.CheckpointAsync(
                project.Id, step.Id, fallback?.Written ?? conversation.Edited, cancellationToken, savedAtEnd ? outcome.RunId : null));
            step.CheckpointRef = checkpoint is null ? null : IStepCheckouts.CheckpointRef(step.Id);
            var editsRecorded = conversation.Reused && await EditsRecordedAsync(attempt, redo, cancellationToken);
            if (StepWorkRules.MustRedo(conversation.Reused, fallback is not null, checkpoint is not null, savedAtEnd, editsRecorded))
            {
                // Edits of the stored runs are gone: the attempt starts again, with new runs and from its first conversation.
                redo++;
                (step.Continuations, step.HandOff) = (0, null);
                await SaveStepAsync(cancellationToken);
                LogRedone(logger, step.StepNumber, step.Attempt, redo);
                continue;
            }

            liveEdits += conversation.SuccessfulEdits;
            var handOff = outcome.HandOff ? StepConversation.ReadHandOff(outcome.Text) : null;
            var finished = handOff is not { Finished: false };
            var next = ContinuationRules.After(finished ? ConversationEnd.Finished : ConversationEnd.LimitReached, step.Continuations, limits.MaxContinuations);
            if (next.Next != ConversationNext.Continue)
            {
                await JudgeAsync(attempt, checkout, checkpoint, fallback, finished, liveEdits, outcome.RunId, cancellationToken);
                return;
            }

            newAttempt = false;
            step.Continuations = next.Continuations;
            step.HandOff = ContinuationRules.CapHandOff(handOff!.Text);
            await SaveStepAsync(cancellationToken);
            LogContinued(logger, step.StepNumber, step.Attempt, step.Continuations);
        }
    }

    /// <summary>The step's checkout: with the edits of its checkpoint, else clean from the branch (and no <c>checkpoint_ref</c>).</summary>
    private async Task<StepCheckout> OpenCheckoutAsync(StepAttempt attempt, CancellationToken cancellationToken)
    {
        var (step, projectId) = (attempt.Step, attempt.Project.Id);
        var restored = step.CheckpointRef is null ? null : await Git(() => checkouts.RestoreAsync(projectId, step.Id, cancellationToken));
        var checkout = restored ?? await Git(async () =>
        {
            await checkouts.DropAsync(projectId, step.Id, cancellationToken);
            var head = await workingCopies.ResolveCommitAsync(projectId, $"refs/heads/{attempt.Working.Branch}", cancellationToken)
                ?? throw new WorkingCopyException($"The branch '{attempt.Working.Branch}' doesn't exist in the working copy.");
            return await checkouts.OpenAsync(projectId, step.Id, head, cancellationToken);
        });
        step.BaseCommit = checkout!.BaseCommit;
        if (restored is null && step.CheckpointRef is not null)
        {
            (step.CheckpointRef, step.HandOff) = (null, null); // the hand-off is about edits that are gone
        }

        await SaveStepAsync(cancellationToken);
        return checkout;
    }

    /// <summary>One conversation of the attempt: its own agent run, tools and limits (FR-631, FR-632).</summary>
    private async Task<Conversation> ConverseAsync(
        StepAttempt attempt, StepCheckout checkout, StepPackMaterial material, AgentLimits limits, string? feedback, int redo, CancellationToken cancellationToken)
    {
        var (step, project, version) = (attempt.Step, attempt.Project, attempt.Version);
        var pack = (await Git(() => packs.BuildAsync(material, step, checkout, feedback, cancellationToken)))!;
        var tools = new RepoToolSession(
            checkout.Path,
            time,
            new RepoToolBudget(limits.MaxToolCalls, limits.MaxToolOutputBytes),
            new RepoToolSessionOptions
            {
                Edits = EditScope(step, version),
                SpecSection = material.SpecSection,
                PlanStep = material.PlanStep,
                FallbackInstruction = StepConversation.FallbackInstruction(step.StepNumber),
                ResultSuffix = (used, _) => limits.LeftLine(used),
            });
        var saver = new CheckpointSaver(db, checkouts, logger, project.Id, step, tools, watchesStep: attempt.Job.StepId is not null);
        var runKey = StepAttemptRecorder.RunKey(step.Id, step.Attempt, step.Continuations, redo);
        var runId = AgentRunRules.RunId(attempt.Job.Id, runKey);
        var reused = await db.AgentRuns.AsNoTracking().AnyAsync(r => r.Id == runId && r.Status == AgentRunStatus.Succeeded, cancellationToken);
        var request = new AgentRunRequest
        {
            ProjectId = project.Id,
            Agent = SdlcAgents.CodeGenerator,
            Job = attempt.Job,
            StepId = step.Id,
            RunKey = runKey,

            // FR-121: the step runs as its specialist (with a composition that has the step's agent).
            SpecialistAgentKey = step.AgentKey,
            LegacyAgentKey = step.LegacyAgentKey,
            Stack = version.Stack,
            Warnings = attempt.LegacyWarning is null ? [] : [AgentRunWarnings.LegacyAgentMapped],
            Inputs = StepPackLoader.PromptValues(pack, project, step.StepNumber),
            InputArtifacts = material.InputArtifacts,
            UserFeedback = pack.Step.Feedback,
            Repo = RepoScope.WorkingTree,
            Conversation = new AgentConversation(tools, new LlmToolLoopOptions
            {
                MaxTurns = limits.MaxTurns + 1, // the hand-off turn is one more
                HandOffPrompt = StepConversation.HandOffPrompt,
                Trim = new LlmTrimOptions(),
                OnTurnCompleted = saver.OnTurnCompletedAsync,
            })
            {
                ContinuationOf = step.Continuations == 0
                    ? null
                    : await PreviousRunAsync(step.Id, runId, cancellationToken),
            },
        };
        try
        {
            var outcome = await agentJob.RunReplyAsync(request, ExecutionJobHandler.ReplySpec, JobTriggers.StageEntered, cancellationToken);
            return new Conversation(outcome, tools.ChangedPaths, tools.SuccessfulEdits, reused);
        }
        catch (JobFailedException) when (saver.Conflicted)
        {
            throw StepChanged();
        }
        catch (JobFailedException ex) when (ex.Transient && attempt.Job.StepId is not null && agentJob.RateLimited)
        {
            throw new JobFailedException(ex.Message, transient: true, ErrorCodes.RateLimited); // §4.137: no new step starts until the retry
        }
        finally
        {
            liveTokens.Remove(runId);
        }
    }

    private static JobFailedException StepChanged() => new(StepChangedMessage, transient: true, ErrorCodes.Conflict);

    /// <summary>
    /// FR-632: the last look at the step's row before its change goes on the branch, where it can't be taken back: a step that
    /// was invalidated, requeued or edited since this job last saved it is not committed, and its edits are dropped.
    /// </summary>
    private async Task RequireUnchangedAsync(ExecutionStep step, CancellationToken cancellationToken)
    {
        if (!await IsUnchangedAsync(step, cancellationToken))
        {
            await stepEdits.DropAsync(step.ProjectId, step.Id);
            throw StepChanged();
        }
    }

    private async Task<bool> IsUnchangedAsync(ExecutionStep step, CancellationToken cancellationToken)
    {
        var now = await db.ExecutionSteps.AsNoTracking()
            .Where(s => s.Id == step.Id)
            .Select(s => new { s.Status, s.RowVersion })
            .FirstOrDefaultAsync(cancellationToken);
        return now is not null && now.Status == StepStatus.InProgress && now.RowVersion == step.RowVersion;
    }

    /// <summary>FR-630, FR-125: exactly the declared files, without the data packs' migrations of the base commit.</summary>
    private static RepoEditScope EditScope(ExecutionStep step, VersionStackContext version) => new(
        step.DeclaredFiles.Select(f => f.Path),
        path => version.Stack?.ProtectedPaths.FirstOrDefault(p => p.ExistingOnBase && p.Protects(path, version.ExistsOnBase)) is { } immutable
            ? $"it already exists on the version's base commit and is immutable ({immutable.Reason}); write a new file instead."
            : null);

    /// <summary>
    /// The run a continuation carries on from: the step's newest one before <paramref name="runId"/> that ended by reaching a
    /// limit. A continuation that was stopped (e.g. by the token budget) isn't one: what replaces it continues the same run.
    /// </summary>
    private async Task<Guid?> PreviousRunAsync(Guid stepId, Guid runId, CancellationToken cancellationToken) =>
        await db.AgentRuns.AsNoTracking()
            .Where(r => r.StepId == stepId && r.Id != runId && r.Status == AgentRunStatus.Succeeded)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// What a reply of whole files adds to the Guardian's input: the step it is for, the files that couldn't be written (with a
    /// violation each, for a refusal the Guardian doesn't know), the violations of the reply itself, and the files that hold
    /// their text now (<see cref="Written"/>).
    /// </summary>
    private sealed record FallbackReply(
        int StepNumber,
        IReadOnlyList<(ProducedFile File, GuardianViolation Refusal)> NotWritten,
        IReadOnlyList<GuardianViolation> Violations,
        IReadOnlyList<string> Written,
        bool Unreadable = false);

    /// <summary>
    /// FR-630: the reply of a model without tools, as in 1.0.0: complete files. Each is written with the tools' own rules; one
    /// they refuse still goes to the Guardian, which names the reason (e.g. <c>PLAN_ALIGNMENT</c>).
    /// </summary>
    private async Task<FallbackReply> WriteFallbackAsync(StepAttempt attempt, StepCheckout checkout, string text, CancellationToken cancellationToken)
    {
        var reply = CodeGeneration.Parse(text);
        if (reply.IsFailure)
        {
            return new FallbackReply(attempt.Step.StepNumber, [], [CodeGeneration.UnreadableViolation(reply.Error!)], [], Unreadable: true);
        }

        var writer = new RepoToolSession(
            checkout.Path,
            time,
            new RepoToolBudget(int.MaxValue, int.MaxValue),
            new RepoToolSessionOptions { Edits = EditScope(attempt.Step, attempt.Version) });
        var written = new List<string>();
        var notWritten = new List<(ProducedFile, GuardianViolation)>();
        var violations = new List<GuardianViolation>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in reply.Value.Files)
        {
            var path = PathRules.Normalize(file.Path);
            if (!paths.Add(path))
            {
                violations.Add(new GuardianViolation(GuardianCheck.SingleStep, ErrorCodes.Guardian.DuplicatePath, ViolationSeverity.Error, $"'{path}' appears more than once in the output.", path));
                continue;
            }

            var arguments = JsonSerializer.Serialize(new { path, content = file.Content });
            var result = await writer.ExecuteAsync(new LlmToolCall(RepoToolNames.WriteFile, RepoToolNames.WriteFile, arguments), cancellationToken);
            if (result.IsError)
            {
                notWritten.Add((file with { Path = path }, new GuardianViolation(
                    GuardianCheck.SingleStep, ErrorCodes.InvalidOutput, ViolationSeverity.Error, $"'{path}' could not be written: {result.Content}", path)));
            }
            else
            {
                written.Add(path);
            }
        }

        return new FallbackReply(reply.Value.StepNumber, notWritten, violations, written);
    }

    /// <summary>FR-32, FR-630: the Guardian on everything the attempt changed, then the join or the rejection.</summary>
    private async Task JudgeAsync(
        StepAttempt attempt, StepCheckout checkout, string? checkpoint, FallbackReply? fallback, bool finished, int liveEdits, Guid runId, CancellationToken cancellationToken)
    {
        var (step, project) = (attempt.Step, attempt.Project);
        var changes = await Git(() => checkouts.ListChangesAsync(project.Id, step.Id, checkout.BaseCommit, cancellationToken)) ?? [];
        var result = await CheckAsync(attempt, changes, fallback, checkout.BaseCommit, [.. attempt.Steps.Select(ExecutionQueries.ToState)], cancellationToken);
        if (NothingLeftToDo(step, fallback, finished, changes.Count > 0, liveEdits))
        {
            await CompleteUnchangedAsync(attempt, runId, cancellationToken);
            return;
        }

        if (!result.Accepted || checkpoint is null)
        {
            await RejectAsync(project.Id, step, result, runId, cancellationToken);
            return;
        }

        if (attempt.Job.StepId is not null)
        {
            await JoinInTurnAsync(attempt, checkout, checkpoint, fallback, result, runId, cancellationToken);
            return;
        }

        var coAuthor = await commitCredit.ForStepAsync(project.Id, attempt.PlanId, cancellationToken);
        await RequireUnchangedAsync(step, cancellationToken);
        var message = CodeGeneration.CommitMessage(step.StepNumber, step.Title, changes.Select(f => f.Path), step.Id, coAuthor);
        var joined = (await Git(() => checkouts.JoinAsync(project.Id, attempt.Working.Branch, step.Id, checkpoint, message, cancellationToken)))!;
        if (joined.Commit is not { } commit)
        {
            // The branch moved under the step: its edits can't be used, so the next attempt starts from the branch as it is now.
            LogDoesNotFit(logger, step.StepNumber, joined.Conflicts.Count);
            step.CheckpointRef = null;
            await RejectAsync(project.Id, step, new GuardianResult([.. result.Violations, DoesNotFit(joined.Conflicts)]), runId, cancellationToken);
            return;
        }

        await CompleteAsync(project.Id, attempt.PlanId, step, attempt.Steps, commit, [.. result.Warnings], attempt.Working, runId, cancellationToken);
    }

    /// <summary>Whether a stored conversation of the attempt (in its current redo) recorded an edit that succeeded.</summary>
    private async Task<bool> EditsRecordedAsync(StepAttempt attempt, int redo, CancellationToken cancellationToken)
    {
        var step = attempt.Step;
        List<Guid> runs = [.. Enumerable.Range(0, step.Continuations + 1).Select(c => AgentRunRules.RunId(attempt.Job.Id, StepAttemptRecorder.RunKey(step.Id, step.Attempt, c, redo)))];
        var logs = await db.AgentRuns.AsNoTracking().Where(r => runs.Contains(r.Id)).Select(r => r.ToolCalls).ToListAsync(cancellationToken);
        return logs.SelectMany(ExecutionRunReader.ToolCalls).Any(c => c.Error is null && RepoToolNames.Edits.Contains(c.Tool));
    }

    /// <summary>
    /// Whether an attempt without any change did its work: its edits went through and the files already were as the step wants
    /// them. An attempt whose edits were all refused, or that made none, did not. The files of a whole-file reply were written
    /// just now, also for a stored reply.
    /// </summary>
    private static bool NothingLeftToDo(ExecutionStep step, FallbackReply? fallback, bool finished, bool hasChanges, int liveEdits) =>
        fallback is null
            ? StepWorkRules.NothingLeftToDo(finished, hasChanges, liveEdits)
            : fallback.StepNumber == step.StepNumber && fallback.NotWritten.Count == 0 && fallback.Violations.Count == 0
                && StepWorkRules.NothingLeftToDo(finished, hasChanges, fallback.Written.Count);

    /// <summary>The work is already on the branch: the step is completed with an empty commit and a warning, as in 1.0.0.</summary>
    private async Task CompleteUnchangedAsync(StepAttempt attempt, Guid runId, CancellationToken cancellationToken)
    {
        var (step, projectId) = (attempt.Step, attempt.Project.Id);
        var coAuthor = await commitCredit.ForStepAsync(projectId, attempt.PlanId, cancellationToken);
        await RequireUnchangedAsync(step, cancellationToken);
        var message = CodeGeneration.CommitMessage(step.StepNumber, step.Title, [], step.Id, coAuthor);
        var commit = (await Git(() => workingCopies.CommitStepAsync(projectId, attempt.Working.Branch, step.Id, [], message, cancellationToken)))!;
        await CompleteAsync(projectId, attempt.PlanId, step, attempt.Steps, commit, [NothingChanged], attempt.Working, runId, cancellationToken);
    }

    /// <summary>The warning of a step completed without a change.</summary>
    private static readonly GuardianViolation NothingChanged = new(
        GuardianCheck.SingleStep, ErrorCodes.Guardian.SingleStep, ViolationSeverity.Warning, "The step changed nothing: the project branch already had its work.");

    private static GuardianViolation DoesNotFit(IReadOnlyList<string> conflicts) => new(
        GuardianCheck.SingleStep,
        ErrorCodes.Conflict,
        ViolationSeverity.Error,
        conflicts.Count == 0
            ? "The project branch no longer holds the commit this step started from, so its change can't be added."
            : $"The project branch changed under this step, so its change can't be added. Conflicting files: {string.Join(", ", conflicts)}.");

    /// <summary>
    /// How the last attempt of a rejected step ended when it was interrupted: by a stop of the token budget (the attempt goes
    /// on, no retry is used, §4.136) or otherwise (its job ended). Both keep their edits. FR-636: a step with a job of its own
    /// only looks at stops of its own jobs, as another step's budget stop says nothing about it.
    /// </summary>
    private async Task<(bool Interrupted, bool BudgetStop)> InterruptionAsync(JobExecution job, ExecutionStep step, CancellationToken cancellationToken)
    {
        if (step.Status != StepStatus.Rejected || step.StartedAt is not { } startedAt)
        {
            return (false, false);
        }

        var last = await db.ExecutionStepAttempts.AsNoTracking()
            .Where(a => a.StepId == step.Id)
            .OrderByDescending(a => a.Attempt)
            .Select(a => (StepAttemptOutcome?)a.Outcome)
            .FirstOrDefaultAsync(cancellationToken);
        if (last != StepAttemptOutcome.Error)
        {
            return (false, false);
        }

        var stops = db.Events.AsNoTracking().Where(e => e.ProjectId == step.ProjectId && e.Type == EventTypes.BudgetExceeded && e.CreatedAt >= startedAt);
        if (job.StepId is null)
        {
            return (true, await stops.AnyAsync(cancellationToken));
        }

        var stepJobs = await db.Jobs.AsNoTracking().Where(j => j.StepId == step.Id).Select(j => j.Id).ToListAsync(cancellationToken);
        var payloads = await stops.Select(e => e.Payload).ToListAsync(cancellationToken);
        return (true, payloads.Any(p => stepJobs.Any(id => p.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>
    /// FR-632: saves the edits after each turn that changed a file, for one conversation. A failed save is logged and tried
    /// again on the next turn: the end of the conversation saves them for good. With <paramref name="watchesStep"/> every turn
    /// also looks whether the step was changed or stopped (§4.137), possibly on another host.
    /// </summary>
    private sealed class CheckpointSaver(
        TevrinDbContext db, IStepCheckouts checkouts, ILogger logger, Guid projectId, ExecutionStep step, RepoToolSession tools, bool watchesStep)
    {
        private int _saved;

        /// <summary>Someone else changed the step's row (a rollback or cascade): the conversation's outcome can't be used.</summary>
        public bool Conflicted { get; private set; }

        public async Task OnTurnCompletedAsync(LlmCompletedTurn turn, CancellationToken cancellationToken)
        {
            var changes = tools.ChangeCount;
            if (changes == _saved)
            {
                await CheckStepAsync(cancellationToken);
                return;
            }

            string? reference;
            try
            {
                reference = await checkouts.CheckpointAsync(projectId, step.Id, tools.ChangedPaths, cancellationToken) is null ? null : IStepCheckouts.CheckpointRef(step.Id);
            }
            catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
            {
                LogCheckpointFailed(logger, ex, step.StepNumber, turn.Turn);
                return;
            }

            _saved = changes;
            if (step.CheckpointRef == reference)
            {
                await CheckStepAsync(cancellationToken);
                return;
            }

            step.CheckpointRef = reference;
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await StopAsync(cancellationToken);
            }
        }

        private async Task CheckStepAsync(CancellationToken cancellationToken)
        {
            if (watchesStep && !await db.ExecutionSteps.AsNoTracking().AnyAsync(s => s.Id == step.Id && s.RowVersion == step.RowVersion, cancellationToken))
            {
                await StopAsync(cancellationToken);
            }
        }

        /// <summary>Reads the step again so the run can still be saved, as failed; this ends the conversation here, and its attempt.</summary>
        private async Task StopAsync(CancellationToken cancellationToken)
        {
            Conflicted = true;
            await db.Entry(step).ReloadAsync(cancellationToken);
            throw new LlmProviderException(StepChangedMessage, transient: false, errorCode: ErrorCodes.Conflict);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepNumber} attempt {Attempt} reached a limit with work left; continuation {Continuation} starts from its edits")]
    private static partial void LogContinued(ILogger logger, int stepNumber, int attempt, int continuation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The edits of step {StepNumber} attempt {Attempt} are gone although its run succeeded; the attempt does its work again (redo {Redo})")]
    private static partial void LogRedone(ILogger logger, int stepNumber, int attempt, int redo);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the edits of step {StepNumber} after turn {Turn}; it is tried again")]
    private static partial void LogCheckpointFailed(ILogger logger, Exception exception, int stepNumber, int turn);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The change of step {StepNumber} doesn't fit the project branch ({ConflictCount} conflicting files); the next attempt starts from the branch")]
    private static partial void LogDoesNotFit(ILogger logger, int stepNumber, int conflictCount);
}
