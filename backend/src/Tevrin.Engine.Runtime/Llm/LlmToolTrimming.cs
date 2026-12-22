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

    /// <summary>The longest text kept of a trimmed error (<see cref="Apply"/>).</summary>
    public const int MaxKeptError = 200;

    /// <summary>
    /// How many of the oldest turns have their results trimmed from now on: <paramref name="current"/> unless
    /// <paramref name="sizeTokens"/> (the last request as sent) is over the threshold, then everything older than the last
    /// <see cref="LlmTrimOptions.KeepTurns"/> turns: <paramref name="exchanges"/> and the turn in progress. A boundary that
    /// exists only moves when that removes at least <see cref="LlmTrimOptions.MinClearTokens"/>.
    /// </summary>
    public static int Boundary(LlmTrimOptions options, int current, IReadOnlyList<LlmToolExchange> exchanges, long sizeTokens)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(exchanges);
        var next = exchanges.Count + 1 - options.KeepTurns;
        if (sizeTokens <= options.ThresholdTokens || next <= current)
        {
            return current;
        }

        var cleared = exchanges.Take(next).Skip(current).Sum(e => e.Results.Sum(r => (long)r.Content.Length)) / LlmToolLoop.CharsPerToken;
        return current > 0 && cleared < options.MinClearTokens ? current : next;
    }

    /// <summary>
    /// The exchanges with the results of the first <paramref name="trimmed"/> replaced by their <see cref="Note"/>. The error
    /// of a call that <paramref name="canRepeat"/> refuses (a failed write) is kept, shortened, so the model still knows it
    /// wasn't applied.
    /// </summary>
    public static IReadOnlyList<LlmToolExchange> Apply(IReadOnlyList<LlmToolExchange> exchanges, int trimmed, Func<LlmToolCall, bool> canRepeat)
    {
        ArgumentNullException.ThrowIfNull(exchanges);
        ArgumentNullException.ThrowIfNull(canRepeat);
        return trimmed <= 0 ? exchanges : [.. exchanges.Select((e, i) => i < trimmed ? Trim(e, canRepeat) : e)];
    }

    /// <summary>The one line that replaces a removed result: the tool, its arguments (shortened), and whether to call it
    /// again (a read) or not (a call that was applied).</summary>
    public static string Note(LlmToolCall call, bool canRepeat)
    {
        ArgumentNullException.ThrowIfNull(call);
        var arguments = Shorten(Whitespace().Replace(call.ArgumentsJson, " ").Trim(), MaxNoteArguments);
        var advice = canRepeat ? "Call the tool again if you need it." : "It was already applied; don't repeat it.";
        return $"[Result removed to save space: {$"{call.Name} {arguments}".Trim()}. {advice}]";
    }

    // Results are in call order; ids aren't used, as a provider without ids may repeat them.
    private static LlmToolExchange Trim(LlmToolExchange exchange, Func<LlmToolCall, bool> canRepeat) =>
        exchange with { Results = [.. exchange.Results.Zip(exchange.Calls, (result, call) => result with { Content = Trimmed(result, call, canRepeat(call)) })] };

    private static string Trimmed(LlmToolResult result, LlmToolCall call, bool canRepeat) =>
        result.IsError && !canRepeat ? Shorten(result.Content, MaxKeptError) : Note(call, canRepeat);

    private static string Shorten(string text, int max) =>
        text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)] + "…";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
