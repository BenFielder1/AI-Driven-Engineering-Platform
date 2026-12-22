using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.RepoTools;

/// <summary><c>outline_file(path)</c> and <c>delete_file(path)</c>: <see cref="Path"/> is normalised and safe.</summary>
public sealed record FilePathArguments(string Path);

/// <summary><c>write_file(path, content)</c>: the complete text of the file.</summary>
public sealed record WriteFileArguments(string Path, string Content);

/// <summary><c>edit_file(path, oldText, newText)</c>: <see cref="OldText"/> must occur exactly once.</summary>
public sealed record EditFileArguments(string Path, string OldText, string NewText);

/// <summary>FR-629, FR-630: the arguments of <c>outline_file</c>, the lookups and the edit tools.</summary>
public static partial class RepoToolArguments
{
    public static Result<FilePathArguments> ParseOutlineFile(string? json) => ParseFilePath(json, edit: false);

    public static Result<FilePathArguments> ParseDeleteFile(string? json) => ParseFilePath(json, edit: true);

    public static Result<WriteFileArguments> ParseWriteFile(string? json)
    {
        if (Parse(json) is not { } args)
        {
            return Invalid<WriteFileArguments>("The arguments must be a JSON object.");
        }

        var path = RequiredPath(args, edit: true);
        if (path.IsFailure)
        {
            return Result.Failure<WriteFileArguments>(path.Error!);
        }

        return TryString(args, out var content, "content") && content is not null
            ? Result.Success(new WriteFileArguments(path.Value, content))
            : Invalid<WriteFileArguments>("'content' is required: the complete text of the file.");
    }

    public static Result<EditFileArguments> ParseEditFile(string? json)
    {
        if (Parse(json) is not { } args)
        {
            return Invalid<EditFileArguments>("The arguments must be a JSON object.");
        }

        var path = RequiredPath(args, edit: true);
        if (path.IsFailure)
        {
            return Result.Failure<EditFileArguments>(path.Error!);
        }

        if (!TryString(args, out var oldText, "oldText", "old_text") || string.IsNullOrEmpty(oldText))
        {
            return Invalid<EditFileArguments>("'oldText' is required: the exact passage to replace.");
        }

        if (!TryString(args, out var newText, "newText", "new_text") || newText is null)
        {
            return Invalid<EditFileArguments>("'newText' is required (an empty string removes the passage).");
        }

        return string.Equals(oldText, newText, StringComparison.Ordinal)
            ? Invalid<EditFileArguments>("'oldText' and 'newText' are the same.")
            : Result.Success(new EditFileArguments(path.Value, oldText, newText));
    }

    /// <summary>The heading or requirement id of <c>read_spec_section(section)</c>.</summary>
    public static Result<string> ParseSpecSection(string? json) => ParseReference(json, "section");

    /// <summary>The step number of <c>read_plan_step(step)</c>, as text.</summary>
    public static Result<string> ParsePlanStep(string? json)
    {
        if (Parse(json) is not { } args)
        {
            return Invalid<string>("The arguments must be a JSON object.");
        }

        return TryInt(args, out var step, "step") && step is >= 1
            ? Result.Success(step.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : Invalid<string>("'step' must be a step number from the plan.");
    }

    private static Result<string> ParseReference(string? json, string name)
    {
        if (Parse(json) is not { } args)
        {
            return Invalid<string>("The arguments must be a JSON object.");
        }

        if (!TryString(args, out var value, name) || string.IsNullOrWhiteSpace(value))
        {
            return Invalid<string>($"'{name}' is required.");
        }

        return value.Length > RepoToolLimits.MaxReferenceLength
            ? Invalid<string>($"'{name}' is longer than {RepoToolLimits.MaxReferenceLength} characters.")
            : Result.Success(value.Trim());
    }

    private static Result<FilePathArguments> ParseFilePath(string? json, bool edit)
    {
        if (Parse(json) is not { } args)
        {
            return Invalid<FilePathArguments>("The arguments must be a JSON object.");
        }

        var path = RequiredPath(args, edit);
        return path.IsFailure ? Result.Failure<FilePathArguments>(path.Error!) : Result.Success(new FilePathArguments(path.Value));
    }

    private static Result<string> RequiredPath(System.Text.Json.JsonElement args, bool edit) =>
        !TryString(args, out var raw, "path") || string.IsNullOrWhiteSpace(raw)
            ? Invalid<string>("'path' is required.")
            : RepoToolPaths.Check(raw, allowRoot: false, edit);
}
