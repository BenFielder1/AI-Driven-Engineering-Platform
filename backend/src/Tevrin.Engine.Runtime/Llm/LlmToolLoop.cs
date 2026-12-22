namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// The provider-agnostic tool loop (FR-71): send the request with the tool definitions; while the model answers with tool
/// calls, execute them in order and send the results back; stop at a final answer. After a <c>TOOL_LIMIT</c> result (or at
/// <see cref="MaxTurns"/>) the next turn is forced to answer without tools. Token counts are summed over all turns.
/// Without tools (<c>null</c> executor) this is one plain <see cref="ILlmProvider.CompleteAsync"/>. A provider without tool
/// support (not <see cref="IToolCallingLlmProvider"/>, or a model that doesn't advertise tools) gets one context-only call
/// (the executor's <see cref="ILlmToolExecutor.FallbackContextAsync"/> appended to the last user message) and the
/// <see cref="ToolsUnsupportedWarning"/> warning.
/// <para>
/// FR-162, §4.24: a final answer cut off by the output cap (<see cref="IsLengthStop"/>) is continued: up to
/// <see cref="MaxContinuations"/> more turns send the answer so far as an <c>assistant</c> message followed by
/// <see cref="ContinuePrompt"/> as a <c>user</c> message (not an assistant prefill, which current Claude models reject), and
/// the parts are joined (<see cref="JoinContinuation"/>). Continuing stops early when the next request would overflow the
/// model's context window (<see cref="FitsContext"/>, <see cref="LlmRequest.ContextTokens"/>), or when the budget hook
/// refuses (<see cref="LlmToolLoopStoppedException"/>). An answer still cut off gets the <see cref="OutputTruncatedWarning"/>
/// warning. Each call to <see cref="RunAsync"/> is one answer with its own allowance (a corrective re-run is a new answer).
/// </para>
/// <para>
/// 1.1.0, §4.136 (<see cref="LlmToolLoopOptions"/>, all optional): the turn limit, a last hand-off turn at a limit (FR-632),
/// trimming of old tool results (FR-634) and a callback after each turn's calls. Without options nothing changes.
/// Consecutive calls the executor declares safe run together (FR-629, <see cref="ILlmToolExecutor.CanRunConcurrently"/>).
/// </para>
/// </summary>
public static class LlmToolLoop
{
    public const string ToolsUnsupportedWarning = "tools_unsupported";

    /// <summary>The final answer still hit the output cap after <see cref="MaxContinuations"/> continuations.</summary>
    public const string OutputTruncatedWarning = Tevrin.Engine.Domain.Agents.AgentRunWarnings.OutputTruncated;

    /// <summary>Model turns per loop: the 25 calls (one per turn at worst), the refused one, and the forced final answer.</summary>
    public const int MaxTurns = 28;

    /// <summary>FR-162: how many times a final answer cut off by the output cap is continued (6 calls in all).</summary>
    public const int MaxContinuations = 5;

    /// <summary>FR-162, §4.24: the characters per token used to estimate a continuation's input.</summary>
    public const int CharsPerToken = 4;

    /// <summary>The shortest repeated text <see cref="JoinContinuation"/> removes where a continuation overlaps the answer.</summary>
    public const int MinOverlap = 20;

    private const int MaxOverlap = 2000;

    public const string ContinuePrompt =
        "Your previous reply was cut off because it reached the output token limit. Continue it from the exact point where it "
        + "stopped. Do not repeat any text that is already written, do not restart a section, and add no preamble or "
        + "commentary: your reply is appended directly to the text so far.";

    /// <param name="provider">The run's provider.</param>
    /// <param name="request">The rendered prompt, model and key.</param>
    /// <param name="tools">The tools (<c>null</c>: one plain call).</param>
    /// <param name="cancellationToken">Cancels the loop.</param>
    /// <param name="onToolTurn">
    /// Called after every turn that asks for tools (before they run) and before every continuation, with the tokens of all
    /// turns so far: the caller records them (so a later failure doesn't lose what was paid for) and returns <c>false</c> to
    /// stop the loop (<see cref="LlmToolLoopStoppedException"/>), e.g. when the token budget is used up.
    /// </param>
    /// <param name="options">FR-631, FR-632, FR-634: limits, hand-off and trimming (<c>null</c>: the defaults). Only for a loop
    /// with tools: a plain call ignores them.</param>
    public static Task<LlmToolLoopResult> RunAsync(
        ILlmProvider provider,
        LlmRequest request,
        ILlmToolExecutor? tools,
        CancellationToken cancellationToken,
        Func<LlmTurnTokens, CancellationToken, Task<bool>>? onToolTurn = null,
        LlmToolLoopOptions? options = null) =>
        RunCoreAsync(provider, request, tools, resume: null, onToolTurn, options, cancellationToken);

    /// <summary>
    /// FR-359, §4.73: continues a stopped tool loop (<see cref="LlmToolLoopResume"/>) without calling the model for its
    /// earlier turns: the rest of the stopped turn's calls, then the next model turn, as <c>RunAsync</c> does from there.
    /// <paramref name="request"/> carries the saved messages.
    /// </summary>
    public static Task<LlmToolLoopResult> ResumeAsync(
        ILlmProvider provider,
        LlmRequest request,
        ILlmToolExecutor tools,
        LlmToolLoopResume resume,
        CancellationToken cancellationToken,
        Func<LlmTurnTokens, CancellationToken, Task<bool>>? onToolTurn = null,
        LlmToolLoopOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(resume);
        return RunCoreAsync(provider, request, tools, resume, onToolTurn, options, cancellationToken);
    }

    /// <summary>
    /// The loop; FR-359: a call the executor suspends (<see cref="LlmToolCallSuspendedException"/>) stops it with
    /// <see cref="LlmToolLoopSuspendedException"/>, and <paramref name="resume"/> continues a stopped one.
    /// </summary>
    private static async Task<LlmToolLoopResult> RunCoreAsync(
        ILlmProvider provider,
        LlmRequest request,
        ILlmToolExecutor? tools,
        LlmToolLoopResume? resume,
        Func<LlmTurnTokens, CancellationToken, Task<bool>>? onToolTurn,
        LlmToolLoopOptions? options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(request);
        options ??= LlmToolLoopOptions.Default;
        options.Validate();
        IToolCallingLlmProvider toolProvider;
        if (resume is not null)
        {
            // The stopped loop called tools on this provider, so it takes them.
            ArgumentNullException.ThrowIfNull(tools);
            toolProvider = provider as IToolCallingLlmProvider
                ?? throw new InvalidOperationException("A tool loop can only be resumed on a provider that calls tools.");
        }
        else if (tools is null)
        {
            var completion = await provider.CompleteAsync(request, cancellationToken);
            return await ContinuePlainAsync(provider, request, completion, [], onToolTurn, cancellationToken);
        }
        else if (provider is not IToolCallingLlmProvider calling || !await calling.SupportsToolsAsync(request, cancellationToken))
        {
            var withContext = WithContext(request, await tools.FallbackContextAsync(cancellationToken));
            var completion = await provider.CompleteAsync(withContext, cancellationToken);
            return await ContinuePlainAsync(provider, withContext, completion, [ToolsUnsupportedWarning], onToolTurn, cancellationToken);
        }
        else
        {
            toolProvider = calling;
        }

        var exchanges = new List<LlmToolExchange>(resume?.Exchanges ?? []);
        int input = 0, output = 0, cached = 0, written = 0;
        var trimmed = 0;
        var first = 1;
        if (resume is not null)
        {
            // FR-634: the boundary stays where it was; when it wasn't saved, it follows from the saved text's size.
            trimmed = options.Trim is not { } trim ? 0
                : resume.TrimmedExchanges is { } saved ? Math.Clamp(saved, 0, exchanges.Count)
                : LlmToolTrimming.Boundary(trim, 0, exchanges, InputChars(request, exchanges) / CharsPerToken);

            // FR-359: the rest of the stopped turn's calls (a later destructive one stops the loop again), then a new turn.
            await RunCallsAsync(tools, resume.Current with { Results = [] }, [.. resume.Current.Results], exchanges, resume.Turn, trimmed, default, options, cancellationToken);
            first = resume.Turn + 1;
        }

        LlmToolRequest TurnRequest(bool force, IReadOnlyList<LlmMessage> trailing) => new()
        {
            Request = request,
            Tools = LlmPromptLayout.Tools(tools.Definitions),
            Exchanges = [.. exchanges],
            ForceFinalAnswer = force,
            TrimmedExchanges = trimmed,
            CanRepeat = tools.CanRunConcurrently,
            TrailingMessages = trailing,
        };

        for (var turn = first; ; turn++)
        {
            LlmToolLoopLimit? limit = tools.LimitReached ? tools.ReachedLimit : turn >= options.MaxTurns ? LlmToolLoopLimit.Turns : null;
            var handOff = limit is not null && options.HandOffPrompt is not null;
            var sent = TurnRequest(limit is not null, handOff ? [new LlmMessage(LlmRole.User, options.HandOffPrompt!)] : []);
            var answer = await toolProvider.CompleteTurnAsync(sent, cancellationToken);
            input += answer.InputTokens;
            output += answer.OutputTokens;
            cached += answer.CachedInputTokens;
            written += answer.CacheWriteTokens;
            if (answer.Calls.Count == 0 || limit is not null)
            {
                var text = answer.Text;
                var stopReason = answer.StopReason;
                var inputChars = InputChars(request, sent.SentExchanges);
                var continuations = 0;

                // FR-632: a hand-off is exactly one turn, so one that is cut off isn't continued.
                for (; !handOff && continuations < MaxContinuations && IsLengthStop(stopReason) && text.Length > 0; continuations++)
                {
                    if (!FitsContext(request.ContextTokens, request.MaxTokens, inputChars, text.Length))
                    {
                        break;
                    }

                    await CheckCanContinueAsync(onToolTurn, input, output, cancellationToken);
                    var next = await toolProvider.CompleteTurnAsync(TurnRequest(force: true, ContinuationMessages(text)), cancellationToken);
                    input += next.InputTokens;
                    output += next.OutputTokens;
                    cached += next.CachedInputTokens;
                    written += next.CacheWriteTokens;
                    turn++;
                    text = JoinContinuation(text, next.Text);
                    stopReason = next.StopReason;
                }

                return new LlmToolLoopResult(
                    new LlmCompletion(text, input, output, stopReason) { CachedInputTokens = cached, CacheWriteTokens = written },
                    turn,
                    IsLengthStop(stopReason) ? [OutputTruncatedWarning] : [],
                    continuations)
                {
                    Limit = limit,
                    IsHandOff = handOff,
                };
            }

            var tokens = new LlmTurnTokens(input, output);
            if (onToolTurn is not null && !await onToolTurn(tokens, cancellationToken))
            {
                throw new LlmToolLoopStoppedException("The tool loop was stopped between turns.", tokens);
            }

            if (options.Trim is { } trimming)
            {
                // FR-634: decided before the calls run, so a loop suspended in this turn keeps the boundary.
                var size = answer.InputTokens > 0 ? answer.InputTokens : InputChars(request, sent.SentExchanges) / CharsPerToken;
                trimmed = LlmToolTrimming.Boundary(trimming, trimmed, exchanges, size);
            }

            await RunCallsAsync(
                tools, new LlmToolExchange(answer.Text, answer.Calls, [], answer.ProviderItems), new List<LlmToolResult>(answer.Calls.Count), exchanges, turn, trimmed, tokens, options, cancellationToken);
        }
    }

    /// <summary>
    /// Runs a turn's calls from the first without a result and adds the turn to <paramref name="exchanges"/>; results are in
    /// call order. FR-629: consecutive calls the executor declares safe run together, every other call on its own, in order.
    /// A call the executor suspends stops the loop: <see cref="LlmToolLoopSuspendedException"/> with where it stopped.
    /// </summary>
    private static async Task RunCallsAsync(
        ILlmToolExecutor tools,
        LlmToolExchange current,
        List<LlmToolResult> results,
        List<LlmToolExchange> exchanges,
        int turn,
        int trimmed,
        LlmTurnTokens tokens,
        LlmToolLoopOptions options,
        CancellationToken cancellationToken)
    {
        var calls = current.Calls;
        while (results.Count < calls.Count)
        {
            var start = results.Count;
            var end = start + 1;
            if (tools.CanRunConcurrently(calls[start]))
            {
                while (end < calls.Count && tools.CanRunConcurrently(calls[end]))
                {
                    end++;
                }
            }

            var batch = calls.Skip(start).Take(end - start).Select(call => ExecuteAsync(tools, call, cancellationToken)).ToArray();

            // No call is left running when the loop stops; the first failure in call order is the one reported.
            Task all = Task.WhenAll(batch);
            await all.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            try
            {
                foreach (var call in batch)
                {
                    results.Add(await call);
                }
            }
            catch (LlmToolCallSuspendedException ex)
            {
                throw new LlmToolLoopSuspendedException(
                    "The tool loop stopped at a call that waits on approval.",
                    new LlmToolLoopSnapshot([.. exchanges], current with { Results = [.. results] }, turn) { TrimmedExchanges = trimmed },
                    tokens,
                    ex);
            }
        }

        var completed = current with { Results = results };
        exchanges.Add(completed);
        if (options.OnTurnCompleted is { } onTurnCompleted)
        {
            await onTurnCompleted(new LlmCompletedTurn(turn, completed, tokens), cancellationToken);
        }
    }

    /// <summary>One call; an exception thrown before its first await is on the task as well.</summary>
    private static async Task<LlmToolResult> ExecuteAsync(ILlmToolExecutor tools, LlmToolCall call, CancellationToken cancellationToken) =>
        await tools.ExecuteAsync(call, cancellationToken);

    /// <summary>Whether a provider stopped because the output cap was reached (Anthropic <c>max_tokens</c>; OpenAI and
    /// Ollama <c>length</c>).</summary>
    public static bool IsLengthStop(string? stopReason) => stopReason is "max_tokens" or "length";

    /// <summary>
    /// <paramref name="text"/> followed by <paramref name="continuation"/>, without the text the continuation repeated: the
    /// longest start of the continuation (at least <see cref="MinOverlap"/> characters) that the text already ends with.
    /// </summary>
    public static string JoinContinuation(string text, string continuation)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(continuation);
        for (var length = Math.Min(MaxOverlap, Math.Min(text.Length, continuation.Length)); length >= MinOverlap; length--)
        {
            if (text.AsSpan().EndsWith(continuation.AsSpan(0, length), StringComparison.Ordinal))
            {
                return string.Concat(text, continuation.AsSpan(length));
            }
        }

        return text + continuation;
    }

    /// <summary>Continues a plain (no tools) completion cut off by the output cap.</summary>
    private static async Task<LlmToolLoopResult> ContinuePlainAsync(
        ILlmProvider provider,
        LlmRequest request,
        LlmCompletion completion,
        IReadOnlyList<string> warnings,
        Func<LlmTurnTokens, CancellationToken, Task<bool>>? onToolTurn,
        CancellationToken cancellationToken)
    {
        var turns = 1;
        var inputChars = InputChars(request, []);
        var continuations = 0;
        for (; continuations < MaxContinuations && IsLengthStop(completion.StopReason) && completion.Text.Length > 0; continuations++)
        {
            if (!FitsContext(request.ContextTokens, request.MaxTokens, inputChars, completion.Text.Length))
            {
                break;
            }

            await CheckCanContinueAsync(onToolTurn, completion.InputTokens, completion.OutputTokens, cancellationToken);
            var next = await provider.CompleteAsync(request.WithMessages([.. request.Messages, .. ContinuationMessages(completion.Text)]), cancellationToken);
            turns++;
            completion = new LlmCompletion(
                JoinContinuation(completion.Text, next.Text),
                completion.InputTokens + next.InputTokens,
                completion.OutputTokens + next.OutputTokens,
                next.StopReason)
            {
                CachedInputTokens = completion.CachedInputTokens + next.CachedInputTokens,
                CacheWriteTokens = completion.CacheWriteTokens + next.CacheWriteTokens,
            };
        }

        return new LlmToolLoopResult(completion, turns, IsLengthStop(completion.StopReason) ? [.. warnings, OutputTruncatedWarning] : warnings, continuations);
    }

    /// <summary>
    /// FR-162, §4.24: whether one more continuation fits the model's context window: the estimated input (the original input
    /// plus the answer so far, at <see cref="CharsPerToken"/> characters per token) must not exceed
    /// <c>contextTokens − maxOutputTokens</c>. An unknown window (<c>null</c> or 0) always fits.
    /// </summary>
    public static bool FitsContext(int? contextTokens, int? maxOutputTokens, long inputChars, long answerChars)
    {
        if (contextTokens is not > 0)
        {
            return true;
        }

        var estimatedInput = (inputChars + answerChars) / CharsPerToken;
        return estimatedInput <= (long)contextTokens.Value - (maxOutputTokens ?? 0);
    }

    /// <summary>The characters of everything a continuation resends before the answer so far: the system prompt, the
    /// messages and the tool exchanges.</summary>
    private static long InputChars(LlmRequest request, IReadOnlyList<LlmToolExchange> exchanges)
    {
        long chars = request.System.Length + request.Messages.Sum(m => (long)m.Content.Length);
        foreach (var exchange in exchanges)
        {
            chars += exchange.AssistantText.Length
                + exchange.Calls.Sum(c => (long)c.Name.Length + c.ArgumentsJson.Length)
                + exchange.Results.Sum(r => (long)r.Content.Length);
        }

        return chars;
    }

    private static async Task CheckCanContinueAsync(Func<LlmTurnTokens, CancellationToken, Task<bool>>? onToolTurn, int input, int output, CancellationToken cancellationToken)
    {
        if (onToolTurn is not null && !await onToolTurn(new LlmTurnTokens(input, output), cancellationToken))
        {
            throw new LlmToolLoopStoppedException("The tool loop was stopped before continuing a truncated answer.", new LlmTurnTokens(input, output));
        }
    }

    private static LlmMessage[] ContinuationMessages(string textSoFar) =>
        [new LlmMessage(LlmRole.Assistant, textSoFar), new LlmMessage(LlmRole.User, ContinuePrompt)];

    /// <summary><paramref name="request"/> with <paramref name="context"/> appended to its last user message.</summary>
    internal static LlmRequest WithContext(LlmRequest request, string? context)
    {
        if (string.IsNullOrWhiteSpace(context))
        {
            return request;
        }

        var messages = request.Messages.ToList();
        var last = messages.FindLastIndex(m => m.Role == LlmRole.User);
        if (last < 0)
        {
            messages.Add(new LlmMessage(LlmRole.User, context));
        }
        else
        {
            messages[last] = messages[last] with { Content = messages[last].Content + "\n\n" + context };
        }

        return request.WithMessages(messages);
    }
}
