namespace Tevrin.Engine.Runtime.Llm;

/// <summary>FR-631, §4.136: a limit of one tool-loop conversation.</summary>
public enum LlmToolLoopLimit
{
    /// <summary>Tool calls.</summary>
    Calls = 0,

    /// <summary>Tool output.</summary>
    Bytes = 1,

    /// <summary>Model turns (<see cref="LlmToolLoopOptions.MaxTurns"/>).</summary>
    Turns = 2,
}

/// <summary>
/// FR-632: a turn whose calls all ran: its 1-based number, the exchange, and the tokens of all turns so far (after
/// <see cref="LlmToolLoop.ResumeAsync"/>: since the resume).
/// </summary>
public sealed record LlmCompletedTurn(int Turn, LlmToolExchange Exchange, LlmTurnTokens Tokens);

/// <summary>
/// FR-634: trimming of old tool results. When a turn's input passes <see cref="ThresholdTokens"/>, the results older than
/// the last <see cref="KeepTurns"/> turns are removed from every later request, in one batch.
/// </summary>
public sealed record LlmTrimOptions
{
    /// <summary>The conversation size that starts trimming; past it again, the boundary may move (<see cref="MinClearTokens"/>).</summary>
    public int ThresholdTokens { get; init; } = 100_000;

    /// <summary>The newest turns that keep their results.</summary>
    public int KeepTurns { get; init; } = 10;

    /// <summary>The least a later move of the boundary must remove (estimated, <see cref="LlmToolLoop.CharsPerToken"/>), as each
    /// move costs the cached prefix. The first boundary doesn't need it.</summary>
    public int MinClearTokens { get; init; } = 20_000;
}

/// <summary>
/// 1.1.0, §4.136: how <see cref="LlmToolLoop"/> runs one conversation. Every default is the loop's behaviour without
/// options. The call and output limits belong to the executor (<see cref="ILlmToolExecutor.LimitReached"/>,
/// <see cref="ILlmToolExecutor.ReachedLimit"/>).
/// </summary>
public sealed record LlmToolLoopOptions
{
    internal static LlmToolLoopOptions Default { get; } = new();

    /// <summary>FR-631: the most model turns, the last one (forced to answer without tools) included.</summary>
    public int MaxTurns { get; init; } = LlmToolLoop.MaxTurns;

    /// <summary>
    /// FR-632: at a limit (calls, output or turns) the model gets exactly one last turn without tools, whose newest message
    /// is this text; the result is marked <see cref="LlmToolLoopResult.IsHandOff"/>. <c>null</c>: it is only forced to answer.
    /// </summary>
    public string? HandOffPrompt { get; init; }

    /// <summary>FR-634: trimming of old tool results; <c>null</c>: off.</summary>
    public LlmTrimOptions? Trim { get; init; }

    /// <summary>FR-632: called after a turn's calls all ran, before the next model turn (e.g. to save a checkpoint).</summary>
    public Func<LlmCompletedTurn, CancellationToken, Task>? OnTurnCompleted { get; init; }

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxTurns, 1);
        if (Trim is { } trim)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(trim.ThresholdTokens, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(trim.KeepTurns, 1);
            ArgumentOutOfRangeException.ThrowIfNegative(trim.MinClearTokens);
        }
    }
}
