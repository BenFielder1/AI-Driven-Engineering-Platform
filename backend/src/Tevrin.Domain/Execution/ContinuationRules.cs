namespace Tevrin.Domain.Execution;

/// <summary>How an execution conversation ended (FR-632, §4.136).</summary>
public enum ConversationEnd
{
    /// <summary>The agent gave its final notes, also when it did so on the last turn after a limit.</summary>
    Finished = 0,

    /// <summary>A limit was reached with work left; the agent wrote a hand-off.</summary>
    LimitReached = 1,

    /// <summary>The project's token budget ran out between turns.</summary>
    BudgetStop = 2,

    /// <summary>The worker crashed or was lost.</summary>
    Crashed = 3,
}

/// <summary>What happens after a conversation.</summary>
public enum ConversationNext
{
    /// <summary>A new conversation starts in the same attempt, from the edits so far and the last hand-off.</summary>
    Continue = 0,

    /// <summary>The edits go to the Guardian as they are.</summary>
    Guardian = 1,

    /// <summary>The step stops with its edits kept; nothing is checked and no retry is used.</summary>
    Stop = 2,
}

/// <summary>What follows a conversation, and the attempt's continuations counted after it.</summary>
public sealed record ConversationDecision(ConversationNext Next, int Continuations);

/// <summary>FR-632, §4.136: carrying on instead of starting again.</summary>
public static class ContinuationRules
{
    /// <summary>The longest hand-off kept.</summary>
    public const int MaxHandOffLength = 4_000;

    /// <summary>
    /// What follows a conversation. A limit starts a continuation until <paramref name="maxContinuations"/> are used, then
    /// the edits go to the Guardian. A crash restarts the conversation and counts as neither a continuation nor a retry.
    /// </summary>
    public static ConversationDecision After(ConversationEnd end, int continuationsUsed, int maxContinuations)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(continuationsUsed);
        ArgumentOutOfRangeException.ThrowIfNegative(maxContinuations);
        return end switch
        {
            ConversationEnd.Finished => new ConversationDecision(ConversationNext.Guardian, continuationsUsed),
            ConversationEnd.LimitReached when continuationsUsed < maxContinuations => new ConversationDecision(ConversationNext.Continue, continuationsUsed + 1),
            ConversationEnd.LimitReached => new ConversationDecision(ConversationNext.Guardian, continuationsUsed),
            ConversationEnd.BudgetStop => new ConversationDecision(ConversationNext.Stop, continuationsUsed),
            ConversationEnd.Crashed => new ConversationDecision(ConversationNext.Continue, continuationsUsed),
            _ => throw new ArgumentOutOfRangeException(nameof(end), end, "Unknown conversation end."),
        };
    }

    /// <summary>The hand-off, at most <see cref="MaxHandOffLength"/> characters; <c>null</c> when it is blank.</summary>
    public static string? CapHandOff(string? handOff) =>
        StepPackText.NullIfBlank(handOff) is { } text ? StepPackText.Cap(text, MaxHandOffLength) : null;
}
