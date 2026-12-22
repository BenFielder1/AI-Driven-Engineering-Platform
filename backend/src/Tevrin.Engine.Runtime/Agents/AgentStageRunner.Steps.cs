using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Agents;

/// <summary>
/// An agent run's <c>output</c> (as the SDLC runner's): the answer, why it stopped, loop warnings, and (FR-312) the output
/// token limit the call used when the host set one.
/// </summary>
public sealed record AgentStageRunOutput(string Text, string StopReason)
{
    public IReadOnlyList<string>? Warnings { get; init; }

    public int? MaxOutputTokens { get; init; }

    public int? Continuations { get; init; }

    /// <summary>FR-631: the limit the conversation reached (<c>calls</c>, <c>bytes</c> or <c>turns</c>); only for a host that
    /// sets <see cref="AgentCallOptions.ToolLoop"/>.</summary>
    public string? Limit { get; init; }

    /// <summary>FR-632: the text is the answer of a hand-off turn (<see cref="LlmToolLoopResult.IsHandOff"/>), else <c>null</c>.</summary>
    public bool? HandOff { get; init; }
}

public sealed partial class AgentStageRunner
{
    private static readonly JsonSerializerOptions OutputJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Step 6: calls the model. Success records tokens, cost, output and latency. A provider error is stored sanitized and
    /// goes to <see cref="AgentStageExtension.OnCallFailedAsync"/> (FR-315: fail, or stay <c>running</c> for the queue);
    /// any other exception is stored by type only (its text may quote the request); a tool loop stopped between turns is
    /// <c>BUDGET_EXCEEDED</c> (FR-26). Cancellation stores the run as cancelled, except under
    /// <see cref="AgentRunPolicy.CommitRunSeparately"/> or for a run under the caller's id, where the run is left
    /// <c>running</c> for the queue's retry (as 0.6.1). After the answer, the token hook gets
    /// <see cref="CancellationToken.None"/>: the call was paid for.
    /// <para>
    /// FR-359: a destructive call stops the loop: its turns so far are recorded, the loop's state saved and the gate raised
    /// (<see cref="SuspendAsync"/>), and the job deferred. <paramref name="resume"/> continues a saved loop.
    /// </para>
    /// </summary>
    private async Task<LlmToolLoopResult> CallAsync(
        AgentAttempt attempt,
        AgentStageExtension extension,
        LlmRequest request,
        AgentToolExecutor? executor,
        AgentCallOptions options,
        CancellationToken cancellationToken,
        LlmToolLoopResume? resume = null)
    {
        var (agentRun, resolved) = (attempt.AgentRun!, attempt.Llm!);

        // FR-605: every request's usage is recorded, so each is priced on its own (§4.134).
        var meter = new LlmUsageMeter(llm.ProviderFor(resolved.Provider));
        using var firstToken = LlmFirstTokenProbe.Start(time);
        var started = time.GetTimestamp();
        var paid = default(LlmTurnTokens);
        string? stopped = null;
        async Task<bool> OnTurn(LlmTurnTokens soFar, CancellationToken token)
        {
            paid = soFar;
            stopped = await extension.CheckToolTurnAsync(attempt, soFar, token);
            return stopped is null;
        }

        LlmToolLoopResult answer;
        try
        {
            // FR-317: the host's tools, else the stage's; an executor with no tools (AgentToolExecutor.None) is a plain call.
            var tools = options.Tools ?? executor;
            answer = resume is null
                ? await LlmToolLoop.RunAsync(meter, request, tools is { Definitions.Count: 0 } ? null : tools, cancellationToken, OnTurn, options.ToolLoop)
                : await LlmToolLoop.ResumeAsync(meter, request, executor!, resume, cancellationToken, OnTurn, options.ToolLoop);
        }
        catch (LlmToolLoopSuspendedException ex) when (options.Tools is null && executor is not null && ex.Snapshot is not null)
        {
            // FR-359: the paid turns are recorded first; the destructive call is saved, never run.
            await RecordCallAsync(attempt, started, firstToken, executor, options, ex.Tokens, meter.Requests);
            throw await SuspendAsync(attempt, extension, request, executor, ex);
        }
        catch (LlmToolLoopStoppedException ex)
        {
            var message = stopped ?? "The tool loop was stopped between turns.";
            await RecordCallAsync(attempt, started, firstToken, executor, options, ex.Tokens, meter.Requests);
            await extension.OnBudgetExceededAsync(attempt, message, CancellationToken.None);
            var failure = new AgentStageFailure(EngineErrorCodes.BudgetExceeded, message);
            await EndFailedCallAsync(attempt, extension, new AgentRunFailureDecision(failure));
            throw Failed(failure);
        }
        catch (Tools.ToolCallBlockedException ex)
        {
            // FR-455, FR-456, §4.107, §4.122: a blocked HTTP tool call (address or secret) sent nothing and isn't a tool
            // result: the stage fails with TOOL_CALL_BLOCKED or SECRET_REQUIRED.
            await RecordCallAsync(attempt, started, firstToken, executor, options, paid, meter.Requests);
            var failure = new AgentStageFailure(ex.ErrorCode, ex.StageMessage);
            await EndFailedCallAsync(attempt, extension, new AgentRunFailureDecision(failure));
            throw Failed(failure);
        }
        catch (LlmProviderException ex)
        {
            var message = SecretRedaction.SanitizeProviderError(ex.Message, resolved.ApiKey);
            await RecordCallAsync(attempt, started, firstToken, executor, options, paid, meter.Requests);
            var decision = await extension.OnCallFailedAsync(attempt, new AgentStageFailure(ex.ErrorCode, message, ex.Transient), ex.StatusCode, CancellationToken.None);
            await EndFailedCallAsync(attempt, extension, decision);
            throw Failed(decision.Failure);
        }
        catch (OperationCanceledException)
        {
            if (!extension.Policy.CommitRunSeparately && attempt.Request.AgentRunId is null)
            {
                await RecordCallAsync(attempt, started, firstToken, executor, options, paid, meter.Requests);
                agentRun.Status = AgentRunStatus.Cancelled;
                agentRun.Error = "The run was cancelled.";
                await store.SaveChangesAsync(CancellationToken.None);
            }
            else if (paid.InputTokens + paid.OutputTokens > 0 && extension.RecordsInterruptedCall(attempt))
            {
                await RecordInterruptedAsync(attempt, extension, () => RecordCallAsync(attempt, started, firstToken, executor, options, paid, meter.Requests));
            }

            throw;
        }
        catch (Exception ex)
        {
            var transient = ex is HttpRequestException or TimeoutException or IOException;
            var message = $"{resolved.Provider.ToWire()} call failed unexpectedly ({ex.GetType().Name}).";
            await RecordCallAsync(attempt, started, firstToken, executor, options, paid, meter.Requests);
            var decision = await extension.OnCallFailedAsync(attempt, new AgentStageFailure(EngineErrorCodes.ProviderError, message, transient)
            {
                ExceptionType = ex.GetType().Name,
                ExceptionDetail = SecretRedaction.SanitizeProviderError(ex.Message, resolved.ApiKey),
            }, null, CancellationToken.None);
            await EndFailedCallAsync(attempt, extension, decision);
            throw Failed(decision.Failure);
        }

        var completion = answer.Completion;
        Finish(agentRun, started, firstToken, executor, options, completion.InputTokens, completion.OutputTokens, meter.Requests);
        agentRun.Status = AgentRunStatus.Succeeded;
        agentRun.Error = null;
        IReadOnlyList<string> warnings = [.. options.Warnings.Concat(answer.Warnings).Where(w => !string.IsNullOrWhiteSpace(w)).Distinct(StringComparer.Ordinal)];
        agentRun.Output = extension.SerializeOutput(
            attempt,
            new AgentStageRunOutput(completion.Text, completion.StopReason)
            {
                Warnings = warnings.Count == 0 ? null : warnings,
                MaxOutputTokens = options.MaxTokens,
                Continuations = answer.Continuations,
                Limit = options.ToolLoop is null || answer.Limit is not { } limit ? null : limit.ToString().ToLowerInvariant(),
                HandOff = answer.IsHandOff ? true : null,
            });
        await hooks.OnTokensUsedAsync(attempt.Run, agentRun, (long)completion.InputTokens + completion.OutputTokens, CancellationToken.None);
        return answer;
    }

    /// <summary>The engine's <c>output</c> JSON: web JSON without nulls.</summary>
    public static string SerializeOutput(AgentStageRunOutput output) => JsonSerializer.Serialize(output, OutputJson);

    /// <summary>A failed call's timings, tool calls and paid turns (FR-26: counted for failed calls too).</summary>
    private async Task RecordCallAsync(
        AgentAttempt attempt, long started, LlmFirstTokenProbe firstToken, AgentToolExecutor? executor, AgentCallOptions options, LlmTurnTokens paid, IReadOnlyList<LlmUsage> requests)
    {
        var agentRun = attempt.AgentRun!;
        Finish(agentRun, started, firstToken, executor, options, paid.InputTokens, paid.OutputTokens, requests);
        if (paid.InputTokens + paid.OutputTokens > 0)
        {
            await hooks.OnTokensUsedAsync(attempt.Run, agentRun, (long)paid.InputTokens + paid.OutputTokens, CancellationToken.None);
        }
    }

    /// <summary>
    /// The finished turns of a cancelled call, on a run that stays <c>running</c>. A failure to save them is only logged: the
    /// caller is stopping, and must see the cancellation.
    /// </summary>
    private async Task RecordInterruptedAsync(AgentAttempt attempt, AgentStageExtension extension, Func<Task> record)
    {
        try
        {
            await record();
            attempt.AgentRun!.CompletedAt = null;
            await CommitAsync(attempt, extension, AgentRunCommitPoint.KeptRunning, AgentRunVerdict.None, CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogInterruptedNotRecorded(logger, ex, attempt.AgentRun!.Id);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The tokens of the interrupted agent run {AgentRunId} could not be recorded")]
    private static partial void LogInterruptedNotRecorded(ILogger logger, Exception exception, Guid agentRunId);

    /// <summary>FR-315: a failed call either stays <c>running</c> (the queue retries) or fails the run and fires the failed hook.</summary>
    private async Task EndFailedCallAsync(AgentAttempt attempt, AgentStageExtension extension, AgentRunFailureDecision decision)
    {
        var agentRun = attempt.AgentRun!;
        var failure = decision.Failure;
        agentRun.Error = Truncate($"{failure.ErrorCode}: {failure.Message}");
        if (decision.KeepRunning && failure.Transient)
        {
            agentRun.Status = AgentRunStatus.Running;
            agentRun.CompletedAt = null;
            await CommitAsync(attempt, extension, AgentRunCommitPoint.KeptRunning, AgentRunVerdict.None, CancellationToken.None);
            return;
        }

        agentRun.Status = AgentRunStatus.Failed;
        await extension.OnRunFailedAsync(attempt, failure, CancellationToken.None);
        await CommitAsync(attempt, extension, AgentRunCommitPoint.Failed, AgentRunVerdict.None, CancellationToken.None);
    }

    /// <summary>
    /// Tokens, cost, duration, latency (FR-297) and tool calls of the attempt, added to what a resumed run already
    /// recorded (a new run starts at zero). FR-605: <paramref name="inputTokens"/> counts every input token (budgets count
    /// them all); the cached and written parts and the cost come from <paramref name="requests"/>, each request priced at
    /// the model's rate on the run's date (§4.134). An unknown price leaves the cost unknown (<c>null</c>), never 0.
    /// </summary>
    private void Finish(
        AgentRun agentRun, long started, LlmFirstTokenProbe firstToken, AgentToolExecutor? executor, AgentCallOptions options, int inputTokens, int outputTokens, IReadOnlyList<LlmUsage> requests)
    {
        agentRun.InputTokens += inputTokens;
        agentRun.OutputTokens += outputTokens;
        agentRun.CachedInputTokens = (agentRun.CachedInputTokens ?? 0) + (int)Math.Min(int.MaxValue, requests.Sum(r => r.CachedInputTokens));
        agentRun.CacheWriteTokens = (agentRun.CacheWriteTokens ?? 0) + (int)Math.Min(int.MaxValue, requests.Sum(r => r.CacheWriteTokens));
        var rate = services.GetService(typeof(ILlmCatalog)) is ILlmCatalog catalog
            ? catalog.RateOn(agentRun.Provider, agentRun.Model, DateOnly.FromDateTime(agentRun.CreatedAt.UtcDateTime))
            : null;
        agentRun.CostEstimate = UsageCost.Add(agentRun.CostEstimate, UsageCost.Of(requests, rate));
        agentRun.DurationMs += (long)time.GetElapsedTime(started).TotalMilliseconds;
        agentRun.LatencyMs = firstToken.LatencyMs(started) ?? agentRun.LatencyMs;
        agentRun.CompletedAt = time.GetUtcNow();
        agentRun.ToolCalls = options.ToolCalls is { } log ? log() ?? agentRun.ToolCalls : executor?.CallsJson() ?? "[]";
    }

    /// <summary>The findings of the output (schema errors, failed <c>validate:</c> guards and the host's checks), or <c>null</c> when valid.</summary>
    private async Task<string?> ValidateAsync(
        AgentAttempt attempt, AgentStageExtension extension, ArtifactDefinition? artifact, string content, CancellationToken cancellationToken)
    {
        IReadOnlyList<SchemaFinding> schemaErrors = artifact is { Format: ArtifactFormat.Json, Schema: { } schema }
            ? schemas.Validate(attempt.PackId, schema, content)
            : [];
        var reasons = new List<string>();
        // D-0.7.0-44: the attempt (number, the reply as sent, the host state) beside the output, for attempt-aware guards.
        var reply = ReadOutput(attempt.AgentRun?.Output)?.Text ?? content;
        var output = new StageOutputFact(artifact?.Key ?? string.Empty, artifact?.Format ?? ArtifactFormat.Markdown, content);
        var facts = FactBag.Empty
            .With(output)
            .With(new StageAttemptFact(attempt.Request.Attempt, reply, attempt.Request.HostState));
        var (run, stage) = (attempt.Run, attempt.Stage);
        foreach (var validation in stage.Validate.Where(v => v.Agent is null))
        {
            // FR-513: a rule entry runs here as a guard would; its findings are the attempt's reasons (FR-377).
            var check = validation.Rule is not null
                ? await Rules.RuleChecks.BindAsync(services, run, null, validation.Rule, null, cancellationToken)
                : new Rules.BoundCheck(validation.Guard!, services.GetPipelineGuard(validation.Guard!) ?? throw Permanent($"Guard '{validation.Guard}' is not bound."), validation.Inputs);

            // FR-509: a guard that declares inputs gets them too (the output it checks is its 'output').
            var guardFacts = check.Inputs is null ? facts : await DeclaredInputs().WithInputsAsync(
                run, attempt.Definition, stage, check.Inputs, output, facts, cancellationToken);
            var result = await check.Guard.EvaluateAsync(new GuardContext(run.Id, run.ProjectId, stage.Id, run.ApprovalMode, guardFacts), cancellationToken);
            if (!result.Ok)
            {
                reasons.AddRange(result.Reasons.Count > 0 ? result.Reasons : [$"{check.Name} rejected the output."]);
            }
        }

        // §8: the attempt's span counts the guards' findings (ids and counts only).
        EngineTelemetry.TagAgentStage(EngineTelemetry.GuardFindingsTag, reasons.Count);

        // FR-350: validator agents' rejecting findings count as the guards' reasons do (none declared: no call). FR-377: the
        // guards run first, in declared order, and a guard rejection skips the validator agents for this attempt (no
        // validator run is recorded), so they only ever check an output every guard passed.
        if (reasons.Count == 0)
        {
            reasons.AddRange(await RunValidatorAgentsAsync(attempt, content, cancellationToken));
        }

        // FR-314: the host's own checks come after the guards' reasons.
        reasons.AddRange(await extension.ValidateOutputAsync(attempt, content, cancellationToken));
        return reasons.Count == 0 && schemaErrors.Count == 0 ? null : StageValidationRules.Findings(reasons, schemaErrors);
    }

    /// <summary>FR-509: the declared inputs resolver on the host's <see cref="Runs.IDeclaredInputsStore"/>.</summary>
    private Runs.InputResolver DeclaredInputs() =>
        new(services.GetService(typeof(Runs.IDeclaredInputsStore)) as Runs.IDeclaredInputsStore
            ?? throw Permanent("Declared inputs need an IDeclaredInputsStore."), time);

    /// <summary>
    /// A new version of the artifact: numbered project-wide (FR-58); only open drafts of the run's own subject are
    /// superseded (§4.10), never another subject's.
    /// </summary>
    private async Task<Artifact> StoreAsync(
        PipelineRun run, ArtifactDefinition definition, string content, AgentRun agentRun, string? variant, int? itemIndex, CancellationToken cancellationToken)
    {
        NewDraftPlan plan;
        if (itemIndex is { } index)
        {
            // FR-355: a map item numbers its own index's versions in the run (one collection; the run-scope unique index
            // includes the item index), so concurrent items never collide or supersede each other.
            var latest = await store.MaxItemVersionAsync(run, definition.Key, index, cancellationToken);
            plan = new NewDraftPlan((latest ?? 0) + 1, latest, []);
        }
        else if (variant is null)
        {
            plan = ArtifactRules.NewDraft(await store.VersionsAsync(run.ProjectId, definition.Key, cancellationToken));
            var drafts = await store.SubjectVersionsAsync(run, definition.Key, plan.SupersededVersions, cancellationToken);
            foreach (var draft in drafts.Where(d => ArtifactRules.CanTransition(d.Status, ArtifactStatus.Superseded)))
            {
                draft.Status = ArtifactStatus.Superseded;
                await hooks.OnArtifactSupersededAsync(run, draft, plan.Version, cancellationToken);
            }
        }
        else
        {
            // FR-345: a fan-out branch numbers its own variant's versions in the run, so concurrent branches never collide
            // (the run-scope unique index includes the variant) and never supersede each other.
            var own = (await store.RunVariantsAsync(run, definition.Key, cancellationToken))
                .FirstOrDefault(a => string.Equals(a.Variant, variant, StringComparison.Ordinal));
            plan = new NewDraftPlan((own?.Version ?? 0) + 1, own?.Version, []);
        }

        var now = time.GetUtcNow();
        var autoLock = definition.Approval == ArtifactApproval.AutoLock;
        var artifact = new Artifact
        {
            ProjectId = run.ProjectId,
            Type = definition.Key,
            Version = plan.Version,
            ParentVersion = plan.ParentVersion,
            Content = content,
            ContentHash = ContentHash.Compute(content),
            Status = autoLock ? ArtifactStatus.Locked : ArtifactStatus.Draft,
            ApprovedAt = autoLock ? now : null,
            CheckpointAtCreation = run.Checkpoint,
            ReleaseVersionId = AgentStageScope.ReleaseVersionOf(run),
            PipelineRunId = run.Id,
            AgentRunId = agentRun.Id,
            Variant = variant,
            ItemIndex = itemIndex,
            CreatedAt = now,
        };
        store.Add(artifact);
        await hooks.OnArtifactCreatedAsync(run, artifact, cancellationToken);
        return artifact;
    }
}
