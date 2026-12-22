using System.Globalization;
using System.Text;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Execution;

/// <summary>Text helpers shared by the step pack, its lookups and the hand-off (FR-628, FR-629, FR-632).</summary>
internal static class StepPackText
{
    private const string Ellipsis = "…";

    /// <summary>
    /// The trimmed text, at most <paramref name="max"/> characters: a longer one is cut at a space or line break where one is
    /// near, and ends with "…".
    /// </summary>
    public static string Cap(string text, int max)
    {
        var trimmed = ContentHash.NormaliseLineEndings(text).Trim();
        if (trimmed.Length <= max)
        {
            return trimmed;
        }

        var end = max - Ellipsis.Length;
        var space = trimmed.LastIndexOfAny([' ', '\n', '\t'], end, end / 5);
        if (space > 0)
        {
            end = space;
        }
        else if (char.IsHighSurrogate(trimmed[end - 1]))
        {
            end--;
        }

        return trimmed[..end].TrimEnd() + Ellipsis;
    }

    public static string? NullIfBlank(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : ContentHash.NormaliseLineEndings(text).Trim();

    public static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    public static string Dependencies(StepPackStep step) =>
        step.Dependencies.Count == 0 ? "none" : string.Join(", ", step.Dependencies.Select(d => "step " + Number(d)));

    /// <summary>A step's whole plan entry (§4.135 "This step"): its lists are left out when empty.</summary>
    public static string Entry(StepPackStep step)
    {
        var sb = new StringBuilder();
        sb.Append("Step ").Append(Number(step.Number)).Append(": ").Append(CodeGeneration.OneLine(step.Title)).Append('\n');
        Line(sb, "Agent", step.AgentKey is null ? [] : [step.AgentKey]);
        sb.Append("Depends on: ").Append(Dependencies(step)).Append('\n');
        Line(sb, "Covers", step.Covers);
        Line(sb, "Sections", step.Sections);
        sb.Append("\nTask:\n").Append(NullIfBlank(step.Task) ?? "none").Append('\n');
        sb.Append("\nFiles to change:\n").Append(step.Files.Count == 0 ? "none" : CodeGeneration.DeclaredFiles(step.Files)).Append('\n');
        Block(sb, "Files to read", List(step.Reads.Select(PathRules.Normalize)));
        Block(sb, "Shared resources", List(step.Shared));
        Block(sb, "User instructions", step.UserInstructions);
        return sb.ToString().TrimEnd();
    }

    /// <summary>What a step left behind: the files it changed and its notes (§4.135 "Earlier work").</summary>
    public static string Work(StepPackStep step)
    {
        var sb = new StringBuilder();
        sb.Append("Files changed:\n").Append(step.Manifest is { Count: > 0 } manifest
            ? string.Join('\n', manifest.Select(f => $"- {PathRules.Normalize(f.Path)} ({(f.Deleted == true ? "deleted" : f.Action.ToWire())})"))
            : "none recorded").Append('\n');
        sb.Append("Notes: ").Append(NullIfBlank(step.Notes) ?? "none");
        return sb.ToString();
    }

    public static string? List(IEnumerable<string> items)
    {
        var lines = items.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => "- " + CodeGeneration.OneLine(i)).ToList();
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    private static void Line(StringBuilder sb, string label, IReadOnlyList<string> items)
    {
        if (items.Count > 0)
        {
            sb.Append(label).Append(": ").Append(string.Join(", ", items.Select(CodeGeneration.OneLine))).Append('\n');
        }
    }

    private static void Block(StringBuilder sb, string label, string? text)
    {
        if (NullIfBlank(text) is { } body)
        {
            sb.Append('\n').Append(label).Append(":\n").Append(body).Append('\n');
        }
    }
}
