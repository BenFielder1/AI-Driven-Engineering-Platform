using System.Text.RegularExpressions;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-634: which old tool results a conversation drops, and the note that replaces them. The boundary only ever moves
/// forward, and only when the conversation is over the threshold, so between moves the request prefix stays cached (§4.134).
/// </summary>
public static partial class LlmToolTrimming
{
    /// <summary>The longest arguments text in a <see cref="Note"/>.</summary>
    public const int MaxNoteArguments = 120;

    /// <summary>
    /// How many of the oldest turns have their results trimmed from now on: <paramref name="current"/> unless
    /// <paramref name="sizeTokens"/> (the last request as sent) is over the threshold, then everything older than the last
    /// <see cref="LlmTrimOptions.KeepTurns"/> of <paramref name="turns"/>.
    /// </summary>
    public static int Boundary(LlmTrimOptions options, int current, int turns, long sizeTokens)
    {
        ArgumentNullException.ThrowIfNull(options);
        return sizeTokens > options.ThresholdTokens ? Math.Max(current, turns - options.KeepTurns) : current;
    }

    /// <summary>The exchanges with the results of the first <paramref name="trimmed"/> replaced by their <see cref="Note"/>.</summary>
    public static IReadOnlyList<LlmToolExchange> Apply(IReadOnlyList<LlmToolExchange> exchanges, int trimmed)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        return trimmed <= 0 ? exchanges : [.. exchanges.Select((e, i) => i < trimmed ? Trim(e) : e)];
    }

    /// <summary>The one line that replaces a removed result: the tool and its arguments, shortened.</summary>
    public static string Note(LlmToolCall? call)
    {
        var arguments = Whitespace().Replace(call?.ArgumentsJson ?? string.Empty, " ").Trim();
        if (arguments.Length > MaxNoteArguments)
        {
            var cut = char.IsHighSurrogate(arguments[MaxNoteArguments - 1]) ? MaxNoteArguments - 1 : MaxNoteArguments;
            arguments = arguments[..cut] + "…";
        }

        return $"[Result removed to save space: {$"{call?.Name} {arguments}".Trim()}. Call the tool again if you need it.]";
    }

    // Results are in call order; ids aren't used, as a provider without ids may repeat them.
    private static LlmToolExchange Trim(LlmToolExchange exchange) =>
        exchange with { Results = [.. exchange.Results.Select((r, i) => r with { Content = Note(i < exchange.Calls.Count ? exchange.Calls[i] : null) })] };

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
