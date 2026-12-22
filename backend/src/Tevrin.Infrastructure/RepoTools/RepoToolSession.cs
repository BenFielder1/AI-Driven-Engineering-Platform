using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Domain.Execution;
using Tevrin.Domain.RepoTools;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Git;

namespace Tevrin.Infrastructure.RepoTools;

/// <summary>
/// One logged repo tool call (FR-71), as stored in <c>agent_runs.tool_calls</c>: the tool, its arguments (secret-redacted,
/// as a JSON object when they parse, else the raw text), the bytes returned to the model, whether the result was
/// truncated, and the error code when the call failed.
/// </summary>
public sealed record RepoToolCallRecord(string Tool, JsonNode? Arguments, int Bytes, bool Truncated, string? Error);

/// <summary>
/// The repo tools of one agent run (FR-71, FR-629, FR-630, NFR-SEC2), over a credential-free snapshot directory
/// (<see cref="IRepoSnapshotProvider"/>) or a step's checkout (<see cref="IStepCheckouts"/>): the read tools, and with
/// <see cref="RepoToolSessionOptions.Edits"/> the edit tools.
/// <list type="bullet">
/// <item>Arguments are validated by <see cref="RepoToolArguments"/>; a path breaking the 0.1.0 §4.6 rules, resolving outside the
/// snapshot or through a symbolic link is <c>UNSAFE_PATH</c> and nothing is read.</item>
/// <item><c>.git/</c> and <c>.aide/</c> are hidden from every tool (<see cref="RepoToolPaths.IsHidden"/>).</item>
/// <item>File content passes through the secret scanner (<see cref="SecretScanner.Redact"/>) before it is returned or searched
/// (a regex can't probe a secret), so flagged lines reach the model as <c>[REDACTED:…]</c>.</item>
/// <item>Per run: the calls and bytes of output of its <see cref="RepoToolBudget"/> (<see cref="RepoToolLimits.MaxCallsPerRun"/>
/// and <see cref="RepoToolLimits.MaxBytesPerRun"/> by default); the next call returns <c>TOOL_LIMIT</c>.</item>
/// <item>Every call, refused ones included, is logged in <see cref="Calls"/>; <see cref="ToJson"/> is the run's
/// <c>tool_calls</c> value.</item>
/// </list>
/// Reads may run at the same time (<see cref="CanRunConcurrently"/>): a call is counted and gets its place in the log before
/// its first await, so both follow the order the calls were started in. Edits run one at a time.
/// </summary>
public sealed partial class RepoToolSession : ILlmToolExecutor
{
    private static readonly JsonSerializerOptions LogJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _root;
    private readonly TimeProvider _time;
    private readonly RepoToolSessionOptions _options;
    private readonly Lock _gate = new();

    /// <summary>One entry per call in start order; <c>null</c> while it runs (and for good when it was cancelled).</summary>
    private readonly List<RepoToolCallRecord?> _calls = [];

    /// <param name="root">The snapshot directory (<see cref="RepoSnapshot.Root"/>) or checkout (<see cref="StepCheckout.Path"/>).</param>
    /// <param name="time">Clock for the search time limit.</param>
    /// <param name="budget">The run's limits (defaults: 25 calls, 400 KB).</param>
    /// <param name="options">The tools beyond FR-71's three (default: none).</param>
    public RepoToolSession(string root, TimeProvider? time = null, RepoToolBudget? budget = null, RepoToolSessionOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(_root))
        {
            throw new DirectoryNotFoundException("The repository snapshot does not exist.");
        }

        _time = time ?? TimeProvider.System;
        Budget = budget ?? new RepoToolBudget();
        _options = options ?? new RepoToolSessionOptions();
        Definitions = _options.Definitions ?? (_options.Edits is null ? RepoToolDefinitions.All : RepoToolDefinitions.Execution);
    }

    public RepoToolBudget Budget { get; }

    public IReadOnlyList<LlmToolDefinition> Definitions { get; }

    public bool LimitReached { get; private set; }

    /// <summary>FR-631: <see cref="LimitReached"/> is about the bytes of output, not the calls.</summary>
    public bool ByteLimitReached { get; private set; }

    public LlmToolLoopLimit ReachedLimit => ByteLimitReached ? LlmToolLoopLimit.Bytes : LlmToolLoopLimit.Calls;

    public IReadOnlyList<RepoToolCallRecord> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls.OfType<RepoToolCallRecord>()];
            }
        }
    }

    /// <summary>The call log as the JSON array stored in <c>agent_runs.tool_calls</c> (<c>[]</c> when none).</summary>
    public string ToJson() => JsonSerializer.Serialize(Calls, LogJson);

    /// <summary>FR-629: whether the call may run at the same time as other such calls: every read offered, no edit, no unknown tool.</summary>
    public bool CanRunConcurrently(LlmToolCall toolCall)
    {
        ArgumentNullException.ThrowIfNull(toolCall);
        return RepoToolNames.Reads.Contains(toolCall.Name, StringComparer.Ordinal) && Definitions.Any(d => d.Name == toolCall.Name);
    }

    public async Task<LlmToolResult> ExecuteAsync(LlmToolCall toolCall, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(toolCall);
        var edit = RepoToolNames.Edits.Contains(toolCall.Name, StringComparer.Ordinal);
        var arguments = edit ? LoggedEdit(toolCall.ArgumentsJson) : LoggedArguments(toolCall.ArgumentsJson);

        // Counted and given its log entry before the first await, so concurrent calls keep their order.
        Started call;
        Outcome? refused = null;
        lock (_gate)
        {
            if (!Budget.TryBeginCall())
            {
                refused = OverLimit();
            }

            call = new Started(toolCall, arguments, _calls.Count, Budget.CallsUsed, edit);
            _calls.Add(null);
        }

        if (refused is not null)
        {
            return Record(call, refused);
        }

        Outcome outcome;
        try
        {
            outcome = toolCall.Name switch
            {
                RepoToolNames.ListFiles => ListFiles(toolCall.ArgumentsJson),
                RepoToolNames.ReadFile => await ReadFileAsync(toolCall.ArgumentsJson, cancellationToken),
                RepoToolNames.SearchCode => await SearchCodeAsync(toolCall.ArgumentsJson, cancellationToken),
                RepoToolNames.OutlineFile => await OutlineFileAsync(toolCall.ArgumentsJson, cancellationToken),
                RepoToolNames.ReadSpecSection => LookUp(RepoToolArguments.ParseSpecSection(toolCall.ArgumentsJson), _options.SpecSection, "specification section"),
                RepoToolNames.ReadPlanStep => LookUp(RepoToolArguments.ParsePlanStep(toolCall.ArgumentsJson), _options.PlanStep, "plan step"),
                RepoToolNames.WriteFile or RepoToolNames.EditFile or RepoToolNames.DeleteFile => Edit(toolCall),
                _ => Failed(RepoToolErrors.InvalidArgument, $"Unknown tool '{Shorten(toolCall.Name, 60)}'. Use {string.Join(", ", Definitions.Select(d => d.Name))}."),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The snapshot is ours, so this is rare (a file vanished, a permission): the model gets a plain failure.
            outcome = Failed(RepoToolErrors.NotFound, "The path could not be read.");
        }

        return Record(call, outcome);
    }

    /// <summary><c>TOOL_LIMIT</c>, naming the limit that was reached. Called under the gate.</summary>
    private Outcome OverLimit()
    {
        LimitReached = true;
        ByteLimitReached = Budget.CallsUsed < Budget.MaxCalls;
        var message = ByteLimitReached
            ? $"This run already read {Budget.MaxBytes / 1024} KB through tools, the limit. Answer now with what you have."
            : $"This run already made {Budget.MaxCalls} tool calls, the limit. Answer now with what you have.";
        return new Outcome(Error(RepoToolErrors.ToolLimit, message), RepoToolErrors.ToolLimit, false);
    }

    /// <summary>For a provider without tool support: a depth-2 listing of the repository, not counted against the budget.</summary>
    public Task<string?> FallbackContextAsync(CancellationToken cancellationToken)
    {
        var (lines, truncated) = List(string.Empty, RepoToolLimits.DefaultListDepth);
        var text = new StringBuilder("<repository_files>\n");
        foreach (var line in lines)
        {
            text.Append(line).Append('\n');
        }

        if (truncated)
        {
            text.Append($"… (truncated at {RepoToolLimits.MaxListEntries} entries)\n");
        }

        text.Append("</repository_files>");
        if (_options.FallbackInstruction is { } instruction)
        {
            text.Append("\n\n").Append(instruction);
        }

        return Task.FromResult<string?>(text.ToString());
    }

    // ------------------------------------------------------------------ tools

    private Outcome ListFiles(string json)
    {
        var parsed = RepoToolArguments.ParseListFiles(json);
        if (parsed.IsFailure)
        {
            return Failed(parsed.Error!);
        }

        var args = parsed.Value;
        if (args.Path.Length > 0)
        {
            if (RepoToolPaths.IsHidden(args.Path))
            {
                return Failed(RepoToolErrors.NotFound, $"'{args.Path}' does not exist.");
            }

            if (!TryResolve(args.Path, out var full, out var unsafePath))
            {
                return unsafePath!;
            }

            if (File.Exists(full))
            {
                return Ok($"{args.Path}  ({new FileInfo(full).Length} bytes)\n", truncated: false);
            }

            if (!Directory.Exists(full))
            {
                return Failed(RepoToolErrors.NotFound, $"'{args.Path}' does not exist.");
            }
        }

        var (lines, truncated) = List(args.Path, args.Depth);
        var header = $"Entries under '{(args.Path.Length == 0 ? "." : args.Path)}' (depth {args.Depth}): {lines.Count}{(truncated ? $", truncated at {RepoToolLimits.MaxListEntries}" : string.Empty)}\n";
        return Ok(header + string.Join('\n', lines) + (lines.Count > 0 ? "\n" : string.Empty), truncated);
    }

    private async Task<Outcome> ReadFileAsync(string json, CancellationToken cancellationToken)
    {
        var parsed = RepoToolArguments.ParseReadFile(json);
        if (parsed.IsFailure)
        {
            return Failed(parsed.Error!);
        }

        var args = parsed.Value;
        var (content, other) = await ReadTextAsync(args.Path, cancellationToken);
        if (content is null)
        {
            return other!;
        }

        var maxBytes = Math.Min(RepoToolLimits.MaxReadBytes, Math.Max(0, Budget.RemainingBytes - 200));
        var slice = RepoFileSlice.Take(content, args.StartLine, args.EndLine, args.EndLine is null ? RepoToolLimits.DefaultReadLines : RepoToolLimits.MaxReadLines, maxBytes);
        var range = slice.LastLine >= slice.FirstLine ? $"lines {slice.FirstLine}-{slice.LastLine}" : $"no lines from {slice.FirstLine}";
        var more = slice switch
        {
            { Truncated: false } => string.Empty,
            _ when args.EndLine is null && slice.LastLine - slice.FirstLine + 1 == RepoToolLimits.DefaultReadLines =>
                $"; truncated at the default {RepoToolLimits.DefaultReadLines} lines, ask for the next range",
            _ => $"; truncated at {RepoToolLimits.MaxReadLines} lines / {maxBytes / 1024} KB, ask for the next range",
        };
        return Ok($"{args.Path} ({range} of {slice.TotalLines}{more})\n{slice.Text}", slice.Truncated);
    }

    /// <summary>FR-629: the file's declarations as <c>line: text</c>.</summary>
    private async Task<Outcome> OutlineFileAsync(string json, CancellationToken cancellationToken)
    {
        var parsed = RepoToolArguments.ParseOutlineFile(json);
        if (parsed.IsFailure)
        {
            return Failed(parsed.Error!);
        }

        var path = parsed.Value.Path;
        var (content, other) = await ReadTextAsync(path, cancellationToken);
        if (content is null)
        {
            return other!;
        }

        var outline = FileOutline.Of(path, content, _time);
        var total = RepoFileSlice.Take(content, 1, null, 1).TotalLines;
        if (outline.Entries.Count == 0 && !outline.Truncated)
        {
            return Ok($"{path} ({total} lines): no declarations found; use read_file.\n", truncated: false);
        }

        var text = new StringBuilder($"{path} ({outline.Entries.Count} declarations in {total} lines{(outline.Truncated ? "; truncated" : string.Empty)})\n");
        foreach (var entry in outline.Entries)
        {
            text.Append(entry.Line).Append(": ").Append(entry.Text).Append('\n');
        }

        return Ok(text.ToString(), outline.Truncated);
    }

    /// <summary>FR-629: a part of the specification or the plan, from the lookup the caller gave.</summary>
    private static Outcome LookUp(Result<string> reference, Func<string, string?>? lookup, string what)
    {
        if (reference.IsFailure)
        {
            return Failed(reference.Error!);
        }

        if (lookup is null)
        {
            return Failed(RepoToolErrors.NotFound, $"This run has no {what} to read.");
        }

        if (lookup(reference.Value) is not { } text)
        {
            return Failed(RepoToolErrors.NotFound, $"There is no {what} '{Shorten(reference.Value, 120)}'. Use the index in the prompt.");
        }

        var shown = SecretScanner.Redact(text);
        var cut = CutToBytes(shown, RepoToolLimits.MaxReadBytes);
        return cut.Length == shown.Length
            ? Ok(shown, truncated: false)
            : Ok($"{cut}\n(truncated at {RepoToolLimits.MaxReadBytes / 1024} KB)\n", truncated: true);
    }

    /// <summary>The redacted text of a visible file, or the result that says why there is none.</summary>
    private async Task<(string? Content, Outcome? Other)> ReadTextAsync(string path, CancellationToken cancellationToken)
    {
        if (RepoToolPaths.IsHidden(path))
        {
            return (null, Failed(RepoToolErrors.NotFound, $"'{path}' does not exist."));
        }

        if (!TryResolve(path, out var full, out var unsafePath))
        {
            return (null, unsafePath);
        }

        if (Directory.Exists(full))
        {
            return (null, Failed(RepoToolErrors.InvalidArgument, $"'{path}' is a directory; use list_files."));
        }

        var info = new FileInfo(full);
        if (!info.Exists)
        {
            return (null, Failed(RepoToolErrors.NotFound, $"'{path}' does not exist."));
        }

        if (info.Length > RepoToolLimits.MaxReadableFileBytes)
        {
            return (null, Failed(RepoToolErrors.FileTooLarge, $"'{path}' is {info.Length} bytes, larger than the {RepoToolLimits.MaxReadableFileBytes / (1024 * 1024)} MB tools can read."));
        }

        var bytes = await File.ReadAllBytesAsync(full, cancellationToken);
        return IsBinary(bytes)
            ? (null, Ok($"'{path}' is a binary file ({bytes.Length} bytes); its content is not shown.\n", truncated: false))
            : (SecretScanner.Redact(Decode(bytes)), null);
    }

    // ------------------------------------------------------------------ file system

    /// <summary>Listing lines (directories end with <c>/</c>, files show their size), breadth by directory, sorted.</summary>
    private (List<string> Lines, bool Truncated) List(string start, int depth)
    {
        var lines = new List<string>();
        var truncated = false;
        Walk(start, 1);
        return (lines, truncated);

        void Walk(string relativeDirectory, int level)
        {
            foreach (var entry in Entries(relativeDirectory))
            {
                if (lines.Count == RepoToolLimits.MaxListEntries)
                {
                    truncated = true;
                    return;
                }

                lines.Add(entry.IsDirectory ? entry.Relative + "/" : $"{entry.Relative}  ({entry.Length} bytes)");
                if (entry.IsDirectory && level < depth)
                {
                    Walk(entry.Relative, level + 1);
                    if (truncated)
                    {
                        return;
                    }
                }
            }
        }
    }

    /// <summary>Every visible file under <paramref name="start"/>, depth-first, sorted.</summary>
    private IEnumerable<(string Relative, string Full)> Files(string start, int depth, int level = 1)
    {
        foreach (var entry in Entries(start))
        {
            if (!entry.IsDirectory)
            {
                yield return (entry.Relative, entry.Full);
            }
            else if (level < depth)
            {
                foreach (var file in Files(entry.Relative, depth, level + 1))
                {
                    yield return file;
                }
            }
        }
    }

    private sealed record Entry(string Relative, string Full, bool IsDirectory, long Length);

    /// <summary>The visible entries of a directory: no links, nothing hidden, sorted ordinally (directories and files mixed).</summary>
    private List<Entry> Entries(string relativeDirectory)
    {
        var directory = relativeDirectory.Length == 0 ? _root : Path.Combine(_root, relativeDirectory.Replace('/', Path.DirectorySeparatorChar));
        var entries = new List<Entry>();
        foreach (var info in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            var relative = relativeDirectory.Length == 0 ? info.Name : relativeDirectory + "/" + info.Name;
            if (RepoToolPaths.IsHidden(relative))
            {
                continue;
            }

            entries.Add(info is DirectoryInfo
                ? new Entry(relative, info.FullName, true, 0)
                : new Entry(relative, info.FullName, false, ((FileInfo)info).Length));
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.Relative, b.Relative));
        return entries;
    }

    /// <summary>The full path inside the snapshot (no link on the way, never <c>.git</c>), else an <c>UNSAFE_PATH</c> outcome.</summary>
    private bool TryResolve(string relative, out string full, out Outcome? unsafePath)
    {
        try
        {
            full = WorkingCopies.Resolve(_root, relative, allowProtected: true);
            unsafePath = null;
            return true;
        }
        catch (WorkingCopyException)
        {
            full = string.Empty;
            unsafePath = Failed(RepoToolPaths.Unsafe(relative));
            return false;
        }
    }

    private static bool IsBinary(byte[] bytes) => Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, 8000)) >= 0;

    private static string Decode(byte[] bytes) => new UTF8Encoding(false).GetString(bytes);

    // ------------------------------------------------------------------ results and the log

    private sealed record Outcome(string Content, string? ErrorCode, bool Truncated);

    private static Outcome Ok(string content, bool truncated) => new(content, null, truncated);

    private static Outcome Failed(DomainError error) => Failed(error.Code, error.Message);

    private static Outcome Failed(string code, string message) => new(Error(code, message), code, false);

    private static string Error(string code, string message) => $"{code}: {message}";

    /// <summary>A counted call: its place in the log, and the calls used up to and including it.</summary>
    private sealed record Started(LlmToolCall Call, JsonNode? Arguments, int Slot, int CallsUsed, bool Edit);

    private LlmToolResult Record(Started call, Outcome outcome)
    {
        lock (_gate)
        {
            if (outcome.ErrorCode is null && Budget.RemainingBytes == 0 && !call.Edit)
            {
                // Calls beside this one used up the bytes: nothing of the result would be left.
                outcome = OverLimit();
            }

            var content = outcome.Content;
            var truncated = outcome.Truncated;
            var bytes = 0;
            if (outcome.ErrorCode is null)
            {
                // The run's byte budget: whatever doesn't fit is cut (on a character boundary). An edit has happened, so its
                // short result always says so.
                bytes = Encoding.UTF8.GetByteCount(content);
                if (bytes > Budget.RemainingBytes && !call.Edit)
                {
                    content = CutToBytes(content, Budget.RemainingBytes);
                    truncated = true;
                    bytes = Encoding.UTF8.GetByteCount(content);
                }

                Budget.Consume(bytes);
            }

            _calls[call.Slot] = new RepoToolCallRecord(Shorten(call.Call.Name, 60), call.Arguments, bytes, truncated, outcome.ErrorCode);

            // FR-631: what is left, after everything else (not counted as output).
            if (_options.ResultSuffix?.Invoke(call.CallsUsed, Budget.MaxCalls) is { Length: > 0 } suffix)
            {
                content += (content.Length == 0 || content.EndsWith('\n') ? string.Empty : "\n") + suffix;
            }

            return new LlmToolResult(call.Call.Id, content, outcome.ErrorCode is not null);
        }
    }

    /// <summary>The arguments as logged: secret-redacted, shortened, a JSON object when they parse.</summary>
    private static JsonNode? LoggedArguments(string json)
    {
        var redacted = SecretScanner.Redact(json ?? string.Empty);
        if (redacted.Length <= RepoToolLimits.MaxLoggedArgumentLength)
        {
            try
            {
                if (JsonNode.Parse(redacted) is JsonObject parsed)
                {
                    return parsed;
                }
            }
            catch (JsonException)
            {
                // Logged as text below.
            }
        }

        return JsonValue.Create(Shorten(redacted, RepoToolLimits.MaxLoggedArgumentLength));
    }

    private static string CutToBytes(string text, int maxBytes)
    {
        if (maxBytes <= 0)
        {
            return string.Empty;
        }

        var encoder = Encoding.UTF8;
        var length = Math.Min(text.Length, maxBytes);
        while (length > 0 && encoder.GetByteCount(text.AsSpan(0, length)) > maxBytes)
        {
            length--;
        }

        if (length > 0 && char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return text[..length];
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
