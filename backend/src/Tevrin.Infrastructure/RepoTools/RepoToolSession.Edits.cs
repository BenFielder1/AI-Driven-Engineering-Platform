using System.Text;
using System.Text.Json.Nodes;
using Tevrin.Domain.Execution;
using Tevrin.Domain.RepoTools;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Infrastructure.RepoTools;

/// <summary>
/// The edit tools (FR-630): <c>write_file</c>, <c>edit_file</c> and <c>delete_file</c>, only on the files of
/// <see cref="RepoToolSessionOptions.Edits"/>. A refused edit leaves the file as it was.
/// </summary>
public sealed partial class RepoToolSession
{
    private readonly Lock _editGate = new();
    private readonly SortedSet<string> _changedPaths = new(StringComparer.Ordinal);
    private int _changeCount;
    private int _successfulEdits;

    /// <summary>FR-632: how many edits changed a file so far; a caller compares it between turns to know when to checkpoint.</summary>
    public int ChangeCount => Volatile.Read(ref _changeCount);

    /// <summary>How many edit calls succeeded so far, with those that found the file already as asked.</summary>
    public int SuccessfulEdits => Volatile.Read(ref _successfulEdits);

    /// <summary>The files this session wrote, edited or deleted, sorted.</summary>
    public IReadOnlyList<string> ChangedPaths
    {
        get
        {
            lock (_editGate)
            {
                return [.. _changedPaths];
            }
        }
    }

    /// <summary>Runs one edit to its end: edits are short, and never interleave.</summary>
    private Outcome Edit(LlmToolCall call)
    {
        lock (_editGate)
        {
            var outcome = call.Name switch
            {
                RepoToolNames.WriteFile => Run(RepoToolArguments.ParseWriteFile(call.ArgumentsJson), Write),
                RepoToolNames.EditFile => Run(RepoToolArguments.ParseEditFile(call.ArgumentsJson), Replace),
                _ => Run(RepoToolArguments.ParseDeleteFile(call.ArgumentsJson), Delete),
            };
            if (outcome.ErrorCode is null)
            {
                Interlocked.Increment(ref _successfulEdits);
            }

            return outcome;
        }
    }

    private static Outcome Run<T>(Result<T> arguments, Func<T, Outcome> edit) =>
        arguments.IsFailure ? Failed(arguments.Error!) : edit(arguments.Value);

    private Outcome Write(WriteFileArguments args)
    {
        if (Target(args.Path, out var full) is { } refused)
        {
            return refused;
        }

        var before = File.Exists(full) ? ReadForEdit(full) : null;
        if (before is { TooLarge: true })
        {
            return TooLarge(args.Path);
        }

        var content = before?.Text is { } existing ? RepoEdits.Rewrite(args.Content, existing) : args.Content;
        if (RepoEdits.CheckContent(content, before?.Text) is { } error)
        {
            return Failed(error);
        }

        var lines = RepoFileSlice.Take(content, 1, null, 1).TotalLines;
        return Save(args.Path, full, before?.Bytes, content, $"{(before is null ? "Created" : "Replaced")} {args.Path} ({lines} line{(lines == 1 ? string.Empty : "s")}).\n");
    }

    private Outcome Replace(EditFileArguments args)
    {
        if (Target(args.Path, out var full) is { } refused)
        {
            return refused;
        }

        if (!File.Exists(full))
        {
            return Failed(RepoToolErrors.NotFound, $"'{args.Path}' does not exist; create it with write_file. Nothing was changed.");
        }

        var before = ReadForEdit(full);
        if (before.TooLarge)
        {
            return TooLarge(args.Path);
        }

        if (before.Text is null)
        {
            return Failed(RepoToolErrors.InvalidArgument, $"'{args.Path}' is not a UTF-8 text file, so it can't be edited. Nothing was changed.");
        }

        var edited = RepoEdits.Replace(before.Text, args.OldText, args.NewText);
        if (edited.IsFailure)
        {
            return Failed(edited.Error!);
        }

        return RepoEdits.CheckContent(edited.Value, before.Text) is { } error
            ? Failed(error)
            : Save(args.Path, full, before.Bytes, edited.Value, $"Edited {args.Path} ({RepoFileSlice.Take(edited.Value, 1, null, 1).TotalLines} lines now).\n");
    }

    private Outcome Delete(FilePathArguments args)
    {
        if (Target(args.Path, out var full) is { } refused)
        {
            return refused;
        }

        if (!File.Exists(full))
        {
            return Failed(RepoToolErrors.NotFound, $"'{args.Path}' does not exist. Nothing was changed.");
        }

        try
        {
            File.Delete(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failed(RepoToolErrors.WriteFailed, $"'{args.Path}' could not be deleted. Nothing was changed.");
        }

        RemoveEmptyDirectories(full);
        Changed(args.Path);
        return Ok($"Deleted {args.Path}.\n", truncated: false);
    }

    /// <summary>The checks every edit passes first; <c>null</c> when <paramref name="full"/> may be written or deleted.</summary>
    private Outcome? Target(string path, out string full)
    {
        full = string.Empty;
        if (_options.Edits is not { } scope)
        {
            return Failed(RepoToolErrors.NotDeclared, "This run may only read the repository. Nothing was changed.");
        }

        if (scope.Check(path) is { } refused)
        {
            return Failed(refused);
        }

        if (!TryResolve(path, out full, out _))
        {
            return Failed(RepoToolPaths.Unsafe(path, edit: true));
        }

        return Directory.Exists(full)
            ? Failed(RepoToolErrors.InvalidArgument, $"'{path}' is a directory. Nothing was changed.")
            : null;
    }

    private static Outcome TooLarge(string path) =>
        Failed(RepoToolErrors.FileTooLarge, $"'{path}' is larger than the {RepoToolLimits.MaxEditableFileBytes / 1024} KB the tools can change. Nothing was changed.");

    /// <summary>A file about to change: its bytes, and its text when it is UTF-8 text (else a rewrite would damage it).</summary>
    private sealed record Before(byte[] Bytes, string? Text, bool TooLarge);

    private static Before ReadForEdit(string full)
    {
        if (new FileInfo(full).Length > RepoToolLimits.MaxEditableFileBytes)
        {
            return new Before([], null, true);
        }

        var bytes = File.ReadAllBytes(full);
        if (IsBinary(bytes))
        {
            return new Before(bytes, null, false);
        }

        try
        {
            return new Before(bytes, new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes), false);
        }
        catch (DecoderFallbackException)
        {
            return new Before(bytes, null, false);
        }
    }

    private Outcome Save(string path, string full, byte[]? before, string content, string done)
    {
        var bytes = new UTF8Encoding(false).GetBytes(content);
        if (before is not null && before.AsSpan().SequenceEqual(bytes))
        {
            return Ok($"{path} already has this text; nothing changed.\n", truncated: false);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PutBack(full, before);
            return Failed(RepoToolErrors.WriteFailed, $"'{path}' could not be written. Nothing was changed.");
        }

        Changed(path);
        return Ok(done, truncated: false);
    }

    /// <summary>After a failed write (e.g. a full disk): the file as it was, as far as the disk allows.</summary>
    private void PutBack(string full, byte[]? before)
    {
        try
        {
            if (before is not null)
            {
                File.WriteAllBytes(full, before);
            }
            else if (File.Exists(full))
            {
                File.Delete(full);
            }

            RemoveEmptyDirectories(full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the step's checkpoint still holds the earlier text.
        }
    }

    /// <summary>Git keeps no empty directories, so none is left behind for list_files to show.</summary>
    private void RemoveEmptyDirectories(string full)
    {
        try
        {
            for (var directory = Path.GetDirectoryName(full);
                directory is not null && directory.Length > _root.Length && Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any();
                directory = Path.GetDirectoryName(directory))
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An empty directory does no harm.
        }
    }

    private void Changed(string path)
    {
        _changedPaths.Add(path);
        Interlocked.Increment(ref _changeCount);
    }

    /// <summary>An edit as logged: the path and the sizes, never the text.</summary>
    private static JsonObject LoggedEdit(string json)
    {
        var logged = new JsonObject();
        try
        {
            if (JsonNode.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json) is JsonObject arguments)
            {
                foreach (var (name, value) in arguments)
                {
                    if (value is not JsonValue text || !text.TryGetValue<string>(out var content))
                    {
                        continue;
                    }

                    if (name == "path")
                    {
                        logged[name] = Shorten(SecretScanner.Redact(content), 300);
                    }
                    else if (LoggedSizes.TryGetValue(name, out var size))
                    {
                        logged[size] = Encoding.UTF8.GetByteCount(content);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException or InvalidOperationException)
        {
            // Malformed arguments (or a repeated name): the call is refused, and the log holds what was read so far.
        }

        return logged;
    }

    private static readonly Dictionary<string, string> LoggedSizes = new(StringComparer.Ordinal)
    {
        ["content"] = "contentBytes",
        ["oldText"] = "oldTextBytes",
        ["old_text"] = "oldTextBytes",
        ["newText"] = "newTextBytes",
        ["new_text"] = "newTextBytes",
    };
}
