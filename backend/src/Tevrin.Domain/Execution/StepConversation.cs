using System.Globalization;

namespace Tevrin.Domain.Execution;

/// <summary>What the agent answered on the last turn after a limit: its final notes (<see cref="Finished"/>) or a hand-off.</summary>
public sealed record HandOffAnswer(bool Finished, string? Text);

/// <summary>
/// FR-630, FR-632, §4.136: the fixed texts of an execution conversation, and reading its last answer. The hand-off prompt has
/// no counts or times in it, so it is the same for every step.
/// </summary>
public static class StepConversation
{
    /// <summary>The first line of a last turn that finished the step.</summary>
    public const string DoneMarker = "DONE";

    /// <summary>The first line of a last turn that left work.</summary>
    public const string HandOffMarker = "HAND-OFF";

    /// <summary>The longest notes of an earlier step a step pack shows (§4.135 "Earlier work").</summary>
    public const int MaxNotesLength = 1_500;

    /// <summary>FR-632: the newest message of the one turn after a limit.</summary>
    public static string HandOffPrompt { get; } = string.Create(CultureInfo.InvariantCulture, $"""
        You have reached the limit of this conversation, so you can't call tools any more. Your edits are saved.

        If the step is finished, answer with {DoneMarker} on the first line, then your final notes.
        If work is left, answer with {HandOffMarker} on the first line, then a hand-off for the agent that carries on: what is done, what is left, and what you learned that it needs (paths, decisions, problems). It sees your edits, not this conversation. Use at most {ContinuationRules.MaxHandOffLength} characters.
        """).ReplaceLineEndings("\n");

    /// <summary>
    /// FR-630: what a model without tool support is told: it can't edit, so it answers with the whole files as one JSON object
    /// (<see cref="CodeGeneration.Parse"/>).
    /// </summary>
    public static string FallbackInstruction(int stepNumber) => string.Create(CultureInfo.InvariantCulture, $$"""
        You have no tools in this run, so you can't edit files. Answer instead with one JSON object and nothing else (no code fences, no commentary):

        {"stepNumber": {{stepNumber}}, "files": [{"path": "<declared path>", "content": "<complete file content>"}], "notes": "<one short paragraph: what you did and anything the reviewer should know>"}

        Every file is complete: its whole content, never a diff, an excerpt or "rest unchanged". Return only files the step declares.
        """).ReplaceLineEndings("\n");

    /// <summary>The answer of the turn after a limit. Without <see cref="DoneMarker"/> on its first line work is left.</summary>
    public static HandOffAnswer ReadHandOff(string? text)
    {
        var (marker, rest) = SplitMarker(text);
        return new HandOffAnswer(marker == DoneMarker, rest);
    }

    /// <summary>
    /// The notes in a run's answer, at most <see cref="MaxNotesLength"/> characters, or <c>null</c>: the answer without its
    /// marker, or the <c>notes</c> of a JSON answer (<see cref="FallbackInstruction"/>, and every run before 1.1.0).
    /// </summary>
    public static string? Notes(string? answer)
    {
        var (_, rest) = SplitMarker(answer);
        if (rest is null)
        {
            return null;
        }

        var notes = CodeGeneration.Parse(rest) is { IsSuccess: true } reply ? StepPackText.NullIfBlank(reply.Value.Notes) : rest;
        return notes is null ? null : StepPackText.Cap(notes, MaxNotesLength);
    }

    private static (string? Marker, string? Body) SplitMarker(string? text)
    {
        if (StepPackText.NullIfBlank(text) is not { } body)
        {
            return (null, null);
        }

        var end = body.IndexOf('\n', StringComparison.Ordinal);
        var first = (end < 0 ? body : body[..end]).Trim().Trim('*', '#', ':', '.', ' ').ToUpperInvariant();
        return first is DoneMarker or HandOffMarker
            ? (first, end < 0 ? null : StepPackText.NullIfBlank(body[end..]))
            : (null, body);
    }
}
