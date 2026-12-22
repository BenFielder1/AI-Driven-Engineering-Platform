using System.Text.Json;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>A tool the model may call (FR-71): its name, what it does and its arguments as a JSON Schema object.</summary>
public sealed record LlmToolDefinition(string Name, string Description, JsonElement InputSchema);

/// <summary>
/// One tool call the model made: the provider's call id (generated when the provider has none), the tool name and its
/// arguments as raw JSON text (an object, or whatever the model sent; the tool validates it).
/// </summary>
public sealed record LlmToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>The result sent back for <see cref="CallId"/>: text for the model, and whether the call failed.</summary>
public sealed record LlmToolResult(string CallId, string Content, bool IsError);

/// <summary>
/// One completed model turn of a tool loop: what the model said, the calls it made and their results.
/// <see cref="ProviderItems"/> (FR-598) is the provider's own record of the turn (<see cref="LlmToolTurn.ProviderItems"/>),
/// sent back unchanged on later turns; <c>null</c> when the provider needs none or the turn was restored from storage.
/// </summary>
public sealed record LlmToolExchange(string AssistantText, IReadOnlyList<LlmToolCall> Calls, IReadOnlyList<LlmToolResult> Results, string? ProviderItems = null);

/// <summary>
/// A tool-use request: the plain <see cref="Request"/> (system prompt, first messages, model, key), the tools, and the
/// exchanges so far, which each provider renders in its own shape after <see cref="LlmRequest.Messages"/>.
/// <see cref="ForceFinalAnswer"/> asks for an answer without further tool calls (Anthropic/OpenAI <c>tool_choice: none</c>;
/// Ollama: tools omitted), used once a tool returned <c>TOOL_LIMIT</c> or the turn cap is reached.
/// </summary>
public sealed class LlmToolRequest
{
    public required LlmRequest Request { get; init; }

    public required IReadOnlyList<LlmToolDefinition> Tools { get; init; }

    public IReadOnlyList<LlmToolExchange> Exchanges { get; init; } = [];

    public bool ForceFinalAnswer { get; init; }

    /// <summary>
    /// FR-634: how many of the oldest <see cref="Exchanges"/> have their results trimmed (0: none). Anthropic clears them on
    /// its side (context editing); every other provider sends <see cref="SentExchanges"/>.
    /// </summary>
    public int TrimmedExchanges { get; init; }

    /// <summary>FR-634: <see cref="Exchanges"/> with the results of the first <see cref="TrimmedExchanges"/> replaced by a
    /// one-line note (<see cref="LlmToolTrimming.Note"/>); the provider's own items stay untouched.</summary>
    public IReadOnlyList<LlmToolExchange> SentExchanges => LlmToolTrimming.Apply(Exchanges, TrimmedExchanges, CanRepeat);

    /// <summary>FR-634: whether a trimmed call may be made again (a read, <see cref="ILlmToolExecutor.CanRunConcurrently"/>);
    /// decides what its note says.</summary>
    public Func<LlmToolCall, bool> CanRepeat { get; init; } = _ => true;

    /// <summary>Messages rendered after the exchanges (a truncated answer and the request to continue it, <see cref="LlmToolLoop"/>).</summary>
    public IReadOnlyList<LlmMessage> TrailingMessages { get; init; } = [];

    public override string ToString() => $"LlmToolRequest {{ {Request}, Tools = {Tools.Count}, Exchanges = {Exchanges.Count}, ForceFinalAnswer = {ForceFinalAnswer}, TrimmedExchanges = {TrimmedExchanges}, TrailingMessages = {TrailingMessages.Count} }}";
}

/// <summary>
/// A model turn: its text, the tool calls it wants (none: this is the final answer), tokens and stop reason.
/// <see cref="InputTokens"/> counts every input token; <see cref="CachedInputTokens"/> and <see cref="CacheWriteTokens"/>
/// are the parts read from and written to the prompt cache (FR-598). <see cref="ProviderItems"/>: JSON the provider needs
/// back unchanged on the next turn of the loop (OpenAI and xAI reasoning items, Gemini's parts with thought signatures,
/// OpenRouter's reasoning details), else <c>null</c>.
/// </summary>
public sealed record LlmToolTurn(string Text, IReadOnlyList<LlmToolCall> Calls, int InputTokens, int OutputTokens, string StopReason)
{
    public int CachedInputTokens { get; init; }

    public int CacheWriteTokens { get; init; }

    /// <summary>FR-605: what the provider says the turn cost in USD (OpenRouter's <c>usage.cost</c>), else <c>null</c>.</summary>
    public decimal? ProviderCost { get; init; }

    public string? ProviderItems { get; init; }
}

/// <summary>
/// The optional tool-use side of a provider (FR-71): Anthropic Messages <c>tools</c>/<c>tool_use</c>/<c>tool_result</c>,
/// OpenAI Chat Completions <c>tools</c>/<c>tool_calls</c>, Ollama <c>tools</c> (when the model advertises it) and the Fake
/// provider's scripts. Driven by <see cref="LlmToolLoop"/>; failures throw <see cref="LlmProviderException"/> as
/// <see cref="ILlmProvider.CompleteAsync"/> does.
/// </summary>
public interface IToolCallingLlmProvider
{
    /// <summary>Whether the model of <paramref name="request"/> takes tools (Ollama asks <c>/api/show</c>; others: yes).</summary>
    Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken);

    Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken);
}

/// <summary>Runs the tools a model calls in a tool loop (e.g. the SDLC repo tools).</summary>
public interface ILlmToolExecutor
{
    IReadOnlyList<LlmToolDefinition> Definitions { get; }

    /// <summary>A call was refused with <c>TOOL_LIMIT</c>: the model must now answer with what it has.</summary>
    bool LimitReached { get; }

    /// <summary>FR-631: which limit <see cref="LimitReached"/> is about (<see cref="LlmToolLoopLimit.Calls"/> or
    /// <see cref="LlmToolLoopLimit.Bytes"/>); only read when it is reached.</summary>
    LlmToolLoopLimit ReachedLimit => LlmToolLoopLimit.Calls;

    /// <summary>
    /// FR-629: whether the call may run at the same time as the calls next to it (a read). Default: no. Consecutive such
    /// calls of a turn run together: <see cref="ExecuteAsync"/> is entered for each in call order, on one thread, up to its
    /// first incomplete await, so count the call and reserve its log entry before awaiting; what follows must be
    /// thread-safe. A call that may suspend the loop (<see cref="LlmToolCallSuspendedException"/>) shouldn't be declared:
    /// the calls after it would run again on resume. FR-634: it also means the call can be repeated, which the note of a
    /// trimmed result tells the model, so the answer must depend on the call only.
    /// </summary>
    bool CanRunConcurrently(LlmToolCall toolCall) => false;

    /// <summary>Executes one call. Never throws for a bad call: errors are results (<see cref="LlmToolResult.IsError"/>).</summary>
    Task<LlmToolResult> ExecuteAsync(LlmToolCall toolCall, CancellationToken cancellationToken);

    /// <summary>Context to add to the prompt when the provider can't call tools (e.g. a file listing), or <c>null</c>.</summary>
    Task<string?> FallbackContextAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The outcome of <see cref="LlmToolLoop.RunAsync"/>: the final answer with tokens summed over every turn, the number of
/// model turns, warnings to record on the run (<see cref="LlmToolLoop.ToolsUnsupportedWarning"/>,
/// <see cref="LlmToolLoop.OutputTruncatedWarning"/>) and how many continuations the answer took (FR-162, 0 to
/// <see cref="LlmToolLoop.MaxContinuations"/>).
/// </summary>
public sealed record LlmToolLoopResult(LlmCompletion Completion, int Turns, IReadOnlyList<string> Warnings, int Continuations = 0)
{
    /// <summary>FR-631, FR-632: the limit that forced the last turn to answer without tools; <c>null</c>: the model finished
    /// by itself.</summary>
    public LlmToolLoopLimit? Limit { get; init; }

    /// <summary>FR-632: the text answers <see cref="LlmToolLoopOptions.HandOffPrompt"/> (a hand-off, or the final notes when
    /// the work is done), not a normal final answer. <see cref="Limit"/> says why.</summary>
    public bool IsHandOff { get; init; }
}

/// <summary>The tokens of the tool loop's completed turns so far (input and output, summed).</summary>
public readonly record struct LlmTurnTokens(int InputTokens, int OutputTokens);

/// <summary>
/// The tool loop was stopped between turns by its observer (e.g. the token budget is used up, FR-26). Carries the tokens of
/// the turns completed before the stop, which were paid for.
/// </summary>
public sealed class LlmToolLoopStoppedException : Exception
{
    public LlmToolLoopStoppedException()
    {
    }

    public LlmToolLoopStoppedException(string message)
        : base(message)
    {
    }

    public LlmToolLoopStoppedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public LlmToolLoopStoppedException(string message, LlmTurnTokens tokens)
        : base(message)
    {
        Tokens = tokens;
    }

    public LlmTurnTokens Tokens { get; }
}

/// <summary>
/// FR-359: thrown by an <see cref="ILlmToolExecutor"/> instead of running <see cref="Call"/>, which waits on a human (a
/// destructive tool's <c>tool_approval</c> gate). The tool loop stops and reports where it was
/// (<see cref="LlmToolLoopSuspendedException"/>).
/// </summary>
public sealed class LlmToolCallSuspendedException : Exception
{
    public LlmToolCallSuspendedException()
    {
    }

    public LlmToolCallSuspendedException(string message)
        : base(message)
    {
    }

    public LlmToolCallSuspendedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public LlmToolCallSuspendedException(string message, LlmToolCall call)
        : base(message)
    {
        Call = call;
    }

    public LlmToolCall? Call { get; }
}

/// <summary>
/// FR-359, §4.73: where a tool loop stopped: the completed <see cref="Exchanges"/>, the <see cref="Current"/> turn (the
/// model's text and calls, and the results of the calls before the waiting one) and its 1-based <see cref="Turn"/>. The
/// waiting call is <c>Current.Calls[Current.Results.Count]</c>.
/// </summary>
public sealed record LlmToolLoopSnapshot(IReadOnlyList<LlmToolExchange> Exchanges, LlmToolExchange Current, int Turn)
{
    /// <summary>The call the loop stopped at.</summary>
    public LlmToolCall Waiting => Current.Calls[Current.Results.Count];

    /// <summary>FR-634: how many of the oldest turns had their results trimmed; pass it on in
    /// <see cref="LlmToolLoopResume.TrimmedExchanges"/>.</summary>
    public int TrimmedExchanges { get; init; }
}

/// <summary>
/// FR-359: the tool loop stopped at a call that waits on a human (<see cref="LlmToolCallSuspendedException"/>). Carries
/// where (<see cref="Snapshot"/>) and the tokens of the turns so far, which were paid for.
/// </summary>
public sealed class LlmToolLoopSuspendedException : Exception
{
    public LlmToolLoopSuspendedException()
    {
    }

    public LlmToolLoopSuspendedException(string message)
        : base(message)
    {
    }

    public LlmToolLoopSuspendedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public LlmToolLoopSuspendedException(string message, LlmToolLoopSnapshot snapshot, LlmTurnTokens tokens, Exception innerException)
        : base(message, innerException)
    {
        Snapshot = snapshot;
        Tokens = tokens;
    }

    public LlmToolLoopSnapshot? Snapshot { get; }

    public LlmTurnTokens Tokens { get; }
}

/// <summary>
/// FR-359, §4.73: continues a stopped tool loop with no repeated model call for its earlier turns: the saved
/// <see cref="Exchanges"/>, then the rest of the <see cref="Current"/> turn's calls (its <c>Results</c> include the decided
/// call's), then the next model turn (<see cref="Turn"/> + 1). The request's messages are the saved ones.
/// </summary>
public sealed record LlmToolLoopResume(IReadOnlyList<LlmToolExchange> Exchanges, LlmToolExchange Current, int Turn)
{
    /// <summary>FR-634: the stopped loop's trim boundary (<see cref="LlmToolLoopSnapshot.TrimmedExchanges"/>); <c>null</c>
    /// (not saved): worked out again from the saved text's size. Only used when the loop trims.</summary>
    public int? TrimmedExchanges { get; init; }
}
