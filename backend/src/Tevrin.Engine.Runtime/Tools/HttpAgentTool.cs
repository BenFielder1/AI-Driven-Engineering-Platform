using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Tools;

/// <summary>
/// FR-456, §4.107 (1.0.0): a user pack's HTTP tool as an <see cref="IAgentTool"/>, run by <see cref="HttpToolCaller"/>. The
/// model sees the tool's key, description and input schema. Every outcome is a tool result in a delimited data block
/// (<see cref="HttpToolResults.DataBlock"/>), an error result for a failure, except a blocked call, which throws
/// <see cref="ToolCallBlockedException"/> so the stage fails with <c>TOOL_CALL_BLOCKED</c>. The result carries the call as
/// recorded (redacted) for the agent run. Tier rules and approval gates are the executor's (0.8.0, FR-358–FR-360).
/// </summary>
public sealed class HttpAgentTool : IAgentTool
{
    private readonly UserPackTool _tool;
    private readonly HttpToolCaller _caller;
    private readonly PackSecretLookup _secrets;

    public HttpAgentTool(UserPackTool tool, HttpToolCaller caller, PackSecretLookup secrets)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(secrets);
        _tool = tool;
        _caller = caller;
        _secrets = secrets;
        Spec = new ToolSpec(tool.Key, tool.Description, SchemaOf(tool.InputSchema));
    }

    public ToolSpec Spec { get; }

    public async Task<ToolResult> InvokeAsync(JsonElement args, CancellationToken cancellationToken)
    {
        HttpToolOutcome outcome;
        try
        {
            outcome = await _caller.CallAsync(_tool, args, _secrets, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never let a tool call fail the stage as a transient error: a retried stage would send a POST or PUT again.
            return new ToolResult(HttpToolResults.DataBlock(_tool.Key, HttpToolResults.Error(HttpToolResults.Unreachable, "The tool call failed.")), IsError: true);
        }

        if (outcome.Kind == HttpToolOutcomeKind.Blocked)
        {
            throw new ToolCallBlockedException(_tool.Key, outcome.ErrorCode ?? EngineErrorCodes.ToolCallBlocked, outcome.Message);
        }

        return new ToolResult(HttpToolResults.DataBlock(_tool.Key, outcome.ResultJson), IsError: outcome.Kind == HttpToolOutcomeKind.Error)
        {
            Http = outcome.Call,
        };
    }

    private static JsonElement SchemaOf(string inputSchema)
    {
        try
        {
            using var document = JsonDocument.Parse(inputSchema);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document.RootElement.Clone();
            }
        }
        catch (JsonException)
        {
        }

        using var empty = JsonDocument.Parse("""{"type":"object","properties":{}}""");
        return empty.RootElement.Clone();
    }
}

/// <summary>
/// FR-455, FR-456, §4.107 rule 2, §4.122: an HTTP tool call was refused before sending: its address isn't allowed
/// (<see cref="EngineErrorCodes.ToolCallBlocked"/>) or a secret it needs has no value or isn't confirmed for its host
/// (<see cref="EngineErrorCodes.SecretRequired"/>). Not a tool result: the agent stage fails with <see cref="ErrorCode"/>.
/// </summary>
public sealed class ToolCallBlockedException : Exception
{
    public ToolCallBlockedException()
        : this("tool", "The tool tried to call an address that isn't allowed.")
    {
    }

    public ToolCallBlockedException(string message)
        : this("tool", message)
    {
    }

    public ToolCallBlockedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Tool = "tool";
        ErrorCode = EngineErrorCodes.ToolCallBlocked;
    }

    public ToolCallBlockedException(string tool, string message)
        : this(tool, EngineErrorCodes.ToolCallBlocked, message)
    {
    }

    public ToolCallBlockedException(string tool, string errorCode, string message)
        : base(message)
    {
        Tool = tool;
        ErrorCode = errorCode;
    }

    /// <summary>The tool's key.</summary>
    public string Tool { get; }

    /// <summary><c>TOOL_CALL_BLOCKED</c> or <c>SECRET_REQUIRED</c>.</summary>
    public string ErrorCode { get; }

    /// <summary>The stage error's message.</summary>
    public string StageMessage => ErrorCode == EngineErrorCodes.SecretRequired
        ? $"The tool '{Tool}' needs a secret: {Message}"
        : $"The tool '{Tool}' tried to call an address that isn't allowed: {Message}";
}

/// <summary>
/// FR-455, FR-456 (1.0.0): the host's pack secrets, read at call time (a snapshot holds secret names, never values). A run
/// of a user pack resolves its pack's secrets by name, each with the hosts it is confirmed for (§4.122); a name with no
/// value is left out. Values are only ever used to send a request: never logged, recorded or returned.
/// </summary>
public interface IPackSecretSource
{
    Task<IReadOnlyDictionary<string, PackSecretValue>> GetAsync(PipelineRun run, IReadOnlyCollection<string> names, CancellationToken cancellationToken);
}
