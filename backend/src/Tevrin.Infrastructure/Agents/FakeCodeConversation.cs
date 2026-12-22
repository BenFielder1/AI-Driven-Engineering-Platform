using System.Text.Json;
using Tevrin.Domain.Execution;
using Tevrin.Domain.RepoTools;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Infrastructure.Agents;

/// <summary>
/// FR-630, FR-632: the Fake Code Generator edits through the real tools: every file of its reply
/// (<see cref="FakeCodeGeneratorResponder"/>, the 1.0.0 JSON) is one <c>write_file</c> call, all in one turn, then it answers
/// with the reply's notes. On the turn after a limit it says it is done, or hands off when it hasn't written yet. Without
/// <c>write_file</c>, or with a reply that isn't that JSON, the reply is the answer.
/// </summary>
public sealed class FakeCodeConversation : IFakeToolConversation
{
    /// <summary>The hand-off of a conversation that reached its limit before it wrote anything.</summary>
    public const string NothingWritten = "Nothing is written yet: every file of the step is left.";

    public string Agent => SdlcAgents.CodeGenerator;

    public FakeToolTurn NextTurn(LlmToolRequest toolRequest, string reply)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        ArgumentNullException.ThrowIfNull(reply);
        if (toolRequest.Tools.All(t => t.Name != RepoToolNames.WriteFile) || CodeGeneration.Parse(reply) is not { IsSuccess: true } parsed)
        {
            return FakeToolTurn.Answer(reply);
        }

        var written = parsed.Value.Files.Count == 0 || toolRequest.Exchanges.Any(e => e.Calls.Any(c => c.Name == RepoToolNames.WriteFile));
        var notes = parsed.Value.Notes ?? "Done.";
        if (toolRequest.ForceFinalAnswer)
        {
            return FakeToolTurn.Answer(written ? $"{StepConversation.DoneMarker}\n{notes}" : $"{StepConversation.HandOffMarker}\n{NothingWritten}");
        }

        return written ? FakeToolTurn.Answer(notes) : new FakeToolTurn(string.Empty, [.. parsed.Value.Files.Select(Write)]);
    }

    /// <summary>The <c>write_file</c> call for <paramref name="file"/>.</summary>
    public static FakeToolCall Write(ProducedFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return new FakeToolCall(RepoToolNames.WriteFile, JsonSerializer.Serialize(new { path = file.Path, content = file.Content }));
    }
}

/// <summary>Reading the Code Generator's step pack (prompt v6): the project's part is in the system text.</summary>
internal static partial class FakePrompt
{
    /// <summary>The data tag in the user message, else in the shared part after the system prompt.</summary>
    public static string PackTag(LlmRequest request, string name) =>
        Tag(request, name) is { Length: > 0 } own ? own : Between(request.System, $"<{name}>\n", $"\n</{name}>");

    /// <summary>
    /// The step's title and the lines of its files (<c>- path (action)</c>), from the plan entry inside
    /// <c>&lt;plan_step&gt;</c>, or from the 1.0.0 prompt's own tags.
    /// </summary>
    public static (string Title, string Files) StepEntry(LlmRequest request, int number)
    {
        if (Tag(request, "step_title") is { Length: > 0 } title)
        {
            return (title, Tag(request, "declared_files"));
        }

        var entry = Tag(request, "plan_step");
        var first = entry.Split('\n')[0];
        var prefix = FormattableString.Invariant($"Step {number}: ");
        const string FilesHeading = "\nFiles to change:\n";
        var at = entry.LastIndexOf(FilesHeading, StringComparison.Ordinal);
        var files = at < 0 ? string.Empty : entry[(at + FilesHeading.Length)..].Split("\n\n")[0];
        return (first.StartsWith(prefix, StringComparison.Ordinal) ? first[prefix.Length..] : FormattableString.Invariant($"Step {number}"), files);
    }

    private static string Between(string text, string open, string close)
    {
        var start = text.IndexOf(open, StringComparison.Ordinal);
        var end = start < 0 ? -1 : text.IndexOf(close, start + open.Length - 1, StringComparison.Ordinal);
        return end < start + open.Length ? string.Empty : text[(start + open.Length)..end].Trim();
    }
}
