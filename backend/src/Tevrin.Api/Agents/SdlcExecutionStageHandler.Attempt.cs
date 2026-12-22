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
        string? LegacyWarning);

    private async Task RunAttemptAsync(StepAttempt attempt, CancellationToken cancellationToken)
    {
        try
        {
            await RunConversationsAsync(attempt, cancellationToken);
        }
        catch (JobFailedException ex) when (ex.ErrorCode == ErrorCodes.Conflict)
        {
            // The step was invalidated while its agent worked (a cascade): its edits go with it.
            if (await db.ExecutionSteps.AsNoTracking().AnyAsync(s => s.Id == attempt.Step.Id && s.Status == StepStatus.Invalidated, CancellationToken.None))
            {
                await stepEdits.DropAsync(attempt.Project.Id, attempt.Step.Id);
            }

            throw;
        }
    }

    private async Task RunConversationsAsync(StepAttempt attempt, CancellationToken cancellationToken)
    {
        var (step, project) = (attempt.Step, attempt.Project);
        var (checkout, restored) = await OpenCheckoutAsync(attempt, cancellationToken);
        var material = (await Git(() => packs.LoadAsync(project, attempt.PlanId, attempt.Steps, cancellationToken)))!;
        var limits = limitOptions.Value.Execution.ToLimits().WithOwnerToolCalls(project.MaxStepToolCalls);

        // FR-633: the findings say what became of the rejected edits; the last attempt's were removed.
        var feedback = CodeGeneration.RetryFeedback(step.Violations, StepRules.StartPoint(new StepAttemptStart(step.Attempt, NewAttempt: true), restored));
        while (true)
        {
            var outcome = await ConverseAsync(attempt, checkout, material, limits, feedback, cancellationToken);
            var fallback = outcome.Warnings.Contains(LlmToolLoop.ToolsUnsupportedWarning)
                ? await WriteFallbackAsync(attempt, checkout, outcome.Text, cancellationToken)
                : null;
            var checkpoint = await Git(() => checkouts.CheckpointAsync(project.Id, step.Id, cancellationToken));
            step.CheckpointRef = checkpoint is null ? null : IStepCheckouts.CheckpointRef(step.Id);

            var handOff = outcome.HandOff ? StepConversation.ReadHandOff(outcome.Text) : null;
            var next = ContinuationRules.After(handOff is { Finished: false } ? ConversationEnd.LimitReached : ConversationEnd.Finished, step.Continuations, limits.MaxContinuations);
            if (next.Next != ConversationNext.Continue)
            {
                await JudgeAsync(attempt, checkout, checkpoint, fallback, outcome.RunId, cancellationToken);
                return;
            }

            step.Continuations = next.Continuations;
            step.HandOff = ContinuationRules.CapHandOff(handOff!.Text);
            await SaveStepAsync(cancellationToken);
            LogContinued(logger, step.StepNumber, step.Attempt, step.Continuations);
        }
    }

    /// <summary>The step's checkout, and whether it holds the edits of its checkpoint.</summary>
    private async Task<(StepCheckout Checkout, bool Restored)> OpenCheckoutAsync(StepAttempt attempt, CancellationToken cancellationToken)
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
        step.CheckpointRef = restored is null ? null : step.CheckpointRef;
        await SaveStepAsync(cancellationToken);
        return (checkout, restored is not null);
    }

    /// <summary>One conversation of the attempt: its own agent run, tools and limits (FR-631, FR-632).</summary>
    private async Task<AgentRunOutcome> ConverseAsync(
        StepAttempt attempt, StepCheckout checkout, StepPackMaterial material, AgentLimits limits, string? feedback, CancellationToken cancellationToken)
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
        var saver = new CheckpointSaver(db, checkouts, logger, project.Id, step, tools);
        var runKey = StepAttemptRecorder.RunKey(step.Id, step.Attempt, step.Continuations);
        var outcome = await agentJob.RunReplyAsync(
            new AgentRunRequest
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
                        : await PreviousRunAsync(step.Id, AgentRunRules.RunId(attempt.Job.Id, runKey), cancellationToken),
                },
            },
            ExecutionJobHandler.ReplySpec,
            JobTriggers.StageEntered,
            cancellationToken);
        return saver.Conflicted
            ? throw new JobFailedException("The step changed while its agent worked.", transient: true, ErrorCodes.Conflict)
            : outcome;
    }

    /// <summary>FR-630, FR-125: exactly the declared files, without the data packs' migrations of the base commit.</summary>
    private static RepoEditScope EditScope(ExecutionStep step, VersionStackContext version) => new(
        step.DeclaredFiles.Select(f => f.Path),
        path => version.Stack?.ProtectedPaths.FirstOrDefault(p => p.ExistingOnBase && p.Protects(path, version.ExistsOnBase)) is { } immutable
            ? $"it already exists on the version's base commit and is immutable ({immutable.Reason}); write a new file instead."
            : null);

    /// <summary>The step's newest run before <paramref name="runId"/>: the one a continuation carries on from.</summary>
    private async Task<Guid?> PreviousRunAsync(Guid stepId, Guid runId, CancellationToken cancellationToken) =>
        await db.AgentRuns.AsNoTracking()
            .Where(r => r.StepId == stepId && r.Id != runId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// What a reply of whole files adds to the Guardian's input: the step it is for, the files that couldn't be written (with a
    /// violation each, for a refusal the Guardian doesn't know), and the violations of the reply itself.
    /// </summary>
    private sealed record FallbackReply(
        int StepNumber,
        IReadOnlyList<(ProducedFile File, GuardianViolation Refusal)> NotWritten,
        IReadOnlyList<GuardianViolation> Violations,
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
            return new FallbackReply(attempt.Step.StepNumber, [], [CodeGeneration.UnreadableViolation(reply.Error!)], Unreadable: true);
        }

        var writer = new RepoToolSession(
            checkout.Path,
            time,
            new RepoToolBudget(int.MaxValue, int.MaxValue),
            new RepoToolSessionOptions { Edits = EditScope(attempt.Step, attempt.Version) });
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
            var written = await writer.ExecuteAsync(new LlmToolCall(RepoToolNames.WriteFile, RepoToolNames.WriteFile, arguments), cancellationToken);
            if (written.IsError)
            {
                notWritten.Add((file with { Path = path }, new GuardianViolation(
                    GuardianCheck.SingleStep, ErrorCodes.InvalidOutput, ViolationSeverity.Error, $"'{path}' could not be written: {written.Content}", path)));
            }
        }

        return new FallbackReply(reply.Value.StepNumber, notWritten, violations);
    }

    /// <summary>FR-32, FR-630: the Guardian on everything the attempt changed, then the join or the rejection.</summary>
    private async Task JudgeAsync(
        StepAttempt attempt, StepCheckout checkout, string? checkpoint, FallbackReply? fallback, Guid runId, CancellationToken cancellationToken)
    {
        var (step, project, version) = (attempt.Step, attempt.Project, attempt.Version);
        var changes = await Git(() => checkouts.ListChangesAsync(project.Id, step.Id, checkout.BaseCommit, cancellationToken)) ?? [];
        List<ProducedFile> files = [.. changes.Select(c => new ProducedFile(c.Path, c.Content ?? string.Empty, c.Kind == StepFileChangeKind.Deleted))];
        var previous = step.Origin == StepOrigin.BuildFix
            ? await Git(() => workingCopies.ReadTextAtCommitAsync(project.Id, checkout.BaseCommit, [.. files.Select(f => f.Path)], MaxPreviousContentBytes, cancellationToken))
            : null;
        var result = fallback is { Unreadable: true }
            ? new GuardianResult([])
            : ExecutionGuardian.Validate(new GuardianInput(
                step.StepNumber,
                fallback?.StepNumber ?? step.StepNumber,
                [.. attempt.Steps.Select(ExecutionQueries.ToState)],
                [.. files, .. (fallback?.NotWritten ?? []).Select(f => f.File)],
                project.MaxFilesPerStep,
                version.ExistsOnBase,
                version.Stack)
            {
                // FR-257: a build-fix step may not hide errors, compared with each file's content before the step.
                BuildFix = previous is not null,
                PreviousContent = previous is null ? null : path => previous.GetValueOrDefault(PathRules.Normalize(path)),
            });
        result = new GuardianResult(
        [
            .. result.Violations,
            .. fallback?.Violations ?? [],
            .. (fallback?.NotWritten ?? []).Select(f => f.Refusal).Where(r => !result.Errors.Any(e => e.Path == r.Path)),
            .. changes.Where(c => c.Binary).Select(c => new GuardianViolation(
                GuardianCheck.SingleStep, ErrorCodes.InvalidOutput, ViolationSeverity.Error, $"'{c.Path}' is not a text file.", c.Path)),
        ]);
        if (!result.Accepted || checkpoint is null)
        {
            await RejectAsync(project.Id, step, result, runId, cancellationToken);
            return;
        }

        var coAuthor = await commitCredit.ForStepAsync(project.Id, attempt.PlanId, cancellationToken);
        var message = CodeGeneration.CommitMessage(step.StepNumber, step.Title, files.Select(f => f.Path), step.Id, coAuthor);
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

    private static GuardianViolation DoesNotFit(IReadOnlyList<string> conflicts) => new(
        GuardianCheck.SingleStep,
        ErrorCodes.Conflict,
        ViolationSeverity.Error,
        conflicts.Count == 0
            ? "The project branch no longer holds the commit this step started from, so its change can't be added."
            : $"The project branch changed under this step, so its change can't be added. Conflicting files: {string.Join(", ", conflicts)}.");

    /// <summary>
    /// How the last attempt of a rejected step ended when it was interrupted: by a stop of the token budget (the attempt goes
    /// on, no retry is used, §4.136) or otherwise (its job ended). Both keep their edits.
    /// </summary>
    private async Task<(bool Interrupted, bool BudgetStop)> InterruptionAsync(ExecutionStep step, CancellationToken cancellationToken)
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
        return last != StepAttemptOutcome.Error
            ? (false, false)
            : (true, await db.Events.AsNoTracking().AnyAsync(
                e => e.ProjectId == step.ProjectId && e.Type == EventTypes.BudgetExceeded && e.CreatedAt >= startedAt, cancellationToken));
    }

    /// <summary>
    /// FR-632: saves the edits after each turn that changed a file, for one conversation. A failed save is logged and tried
    /// again on the next turn: the end of the conversation saves them for good.
    /// </summary>
    private sealed class CheckpointSaver(
        TevrinDbContext db, IStepCheckouts checkouts, ILogger logger, Guid projectId, ExecutionStep step, RepoToolSession tools)
    {
        private int _saved;

        /// <summary>Someone else changed the step's row (a rollback or cascade): the conversation's outcome can't be used.</summary>
        public bool Conflicted { get; private set; }

        public async Task OnTurnCompletedAsync(LlmCompletedTurn turn, CancellationToken cancellationToken)
        {
            var changes = tools.ChangeCount;
            if (changes == _saved || Conflicted)
            {
                return;
            }

            string? reference;
            try
            {
                reference = await checkouts.CheckpointAsync(projectId, step.Id, cancellationToken) is null ? null : IStepCheckouts.CheckpointRef(step.Id);
            }
            catch (Exception ex) when (ex is GitCommandException or WorkingCopyException or IOException or UnauthorizedAccessException)
            {
                LogCheckpointFailed(logger, ex, step.StepNumber, turn.Turn);
                return;
            }

            _saved = changes;
            if (step.CheckpointRef == reference)
            {
                return;
            }

            step.CheckpointRef = reference;
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Read again so the run can still be saved; the attempt ends after the conversation.
                Conflicted = true;
                await db.Entry(step).ReloadAsync(cancellationToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Step {StepNumber} attempt {Attempt} reached a limit with work left; continuation {Continuation} starts from its edits")]
    private static partial void LogContinued(ILogger logger, int stepNumber, int attempt, int continuation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the edits of step {StepNumber} after turn {Turn}; it is tried again")]
    private static partial void LogCheckpointFailed(ILogger logger, Exception exception, int stepNumber, int turn);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The change of step {StepNumber} doesn't fit the project branch ({ConflictCount} conflicting files); the next attempt starts from the branch")]
    private static partial void LogDoesNotFit(ILogger logger, int stepNumber, int conflictCount);
}
