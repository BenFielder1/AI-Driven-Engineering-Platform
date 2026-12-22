using System.Globalization;

namespace Tevrin.Domain.Agents;

/// <summary>Which limit of <see cref="AgentLimits"/> a conversation reached.</summary>
public enum AgentLimitReached
{
    ToolCalls = 0,
    Turns = 1,
    ToolOutput = 2,
}

/// <summary>
/// FR-631, §4.136: what one agent conversation may use, and how many continuations an attempt may have. Several calls in one
/// turn count as separate calls but one turn.
/// </summary>
public sealed record AgentLimits(int MaxToolCalls, int MaxTurns, int MaxToolOutputBytes, int MaxContinuations)
{
    /// <summary>The fewest tool calls an Owner may set for execution.</summary>
    public const int MinOwnerToolCalls = 40;

    /// <summary>The most tool calls an Owner may set for execution.</summary>
    public const int MaxOwnerToolCalls = 200;

    /// <summary>From this many calls left, every tool result adds advice to finish.</summary>
    public const int AdviceFromCallsLeft = 10;

    /// <summary>The defaults of an execution step.</summary>
    public static AgentLimits Execution { get; } = new(80, 60, 800 * 1024, 2);

    /// <summary>The defaults of every other agent.</summary>
    public static AgentLimits Other { get; } = new(50, 40, 500 * 1024, 0);

    /// <summary>Whether an Owner may set this many tool calls (40–200).</summary>
    public static bool IsOwnerToolCalls(int toolCalls) => toolCalls is >= MinOwnerToolCalls and <= MaxOwnerToolCalls;

    /// <summary>These limits with the project's own number of tool calls; unchanged when it has none.</summary>
    public AgentLimits WithOwnerToolCalls(int? toolCalls)
    {
        if (toolCalls is not { } calls)
        {
            return this;
        }

        return IsOwnerToolCalls(calls)
            ? this with { MaxToolCalls = calls }
            : throw new ArgumentOutOfRangeException(nameof(toolCalls), calls, $"Tool calls must be {MinOwnerToolCalls} to {MaxOwnerToolCalls}.");
    }

    /// <summary>The limit these counts have reached, or <c>null</c> while the conversation may go on.</summary>
    public AgentLimitReached? Reached(int toolCalls, int turns, long toolOutputBytes) =>
        toolCalls >= MaxToolCalls ? AgentLimitReached.ToolCalls
        : turns >= MaxTurns ? AgentLimitReached.Turns
        : toolOutputBytes >= MaxToolOutputBytes ? AgentLimitReached.ToolOutput
        : null;

    /// <summary>
    /// The last line of every tool result: <c>[12 of 80 calls left]</c>. At 10 or fewer left it adds "finish or leave a
    /// hand-off", or "finish soon" for an agent that can't be continued.
    /// </summary>
    public string LeftLine(int toolCallsUsed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(toolCallsUsed);
        var left = Math.Max(0, MaxToolCalls - toolCallsUsed);
        var line = string.Create(CultureInfo.InvariantCulture, $"[{left} of {MaxToolCalls} calls left]");
        return left > AdviceFromCallsLeft ? line : line + (MaxContinuations > 0 ? " finish or leave a hand-off" : " finish soon");
    }
}
