using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-455, FR-457 (1.0.0, M91): a user pack's HTTP tools and the tool test. The rules are the engine's
/// (<see cref="UserPackComponentChecks.Tool"/>, <see cref="HttpToolRules"/>); the test runs through the same executor as an
/// agent's call (<see cref="HttpToolCaller"/>), with the pack's secrets read at call time.
/// </summary>
internal sealed partial class UserPackEditor
{
    private const string ArgumentsField = "arguments";

    public async Task<Result<IReadOnlyList<PackToolDto>>> ListToolsAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var tools = await ListAsync(projectId, db.PackTools, t => t, cancellationToken);
        if (tools.IsFailure)
        {
            return Result.Failure<IReadOnlyList<PackToolDto>>(tools.Error!);
        }

        var agents = tools.Value.Count == 0 ? [] : await AgentToolsAsync(tools.Value[0].PackId, cancellationToken);
        return Result.Success<IReadOnlyList<PackToolDto>>([.. tools.Value.Select(t => ToDto(t, agents))]);
    }

    public async Task<Result<PackToolDto>> GetToolAsync(Guid projectId, string key, CancellationToken cancellationToken)
    {
        var tool = await FindAsync(projectId, db.PackTools, key, cancellationToken);
        return tool.IsFailure
            ? Result.Failure<PackToolDto>(tool.Error!)
            : Result.Success(ToDto(tool.Value, await AgentToolsAsync(tool.Value.PackId, cancellationToken)));
    }

    public Task<Result<PackToolDto>> CreateToolAsync(Guid projectId, CreatePackToolRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => CreateToolCoreAsync(projectId, request, cancellationToken), cancellationToken);

    private async Task<Result<PackToolDto>> CreateToolCoreAsync(Guid projectId, CreatePackToolRequest request, CancellationToken cancellationToken)
    {
        var pack = await NewComponentAsync(projectId, db.PackTools, PackComponentKind.Tool, request.Key, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackToolDto>(pack.Error!);
        }

        var tool = new PackTool { PackId = pack.Value.Id, Key = request.Key! };
        if (Apply(tool, request.Title, request.Description, request.InputSchema, request.Method, request.Url, request.Headers, request.Tier) is { } invalid)
        {
            return Result.Failure<PackToolDto>(invalid);
        }

        db.PackTools.Add(tool);
        return await SavedToolAsync(tool, cancellationToken);
    }

    public async Task<Result<PackToolDto>> UpdateToolAsync(Guid projectId, string key, UpdatePackToolRequest request, CancellationToken cancellationToken)
    {
        var tool = await FindAsync(projectId, db.PackTools, key, cancellationToken);
        if (tool.IsFailure)
        {
            return Result.Failure<PackToolDto>(tool.Error!);
        }

        Expect(tool.Value, request.Version);
        return Apply(tool.Value, request.Title, request.Description, request.InputSchema, request.Method, request.Url, request.Headers, request.Tier) is { } invalid
            ? Result.Failure<PackToolDto>(invalid)
            : await SavedToolAsync(tool.Value, cancellationToken);
    }

    /// <summary>FR-455, §4.103: a tool a pipeline lists, or an agent may call, can't be deleted (409 naming them).</summary>
    public Task<Result> DeleteToolAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackTools, PackComponentKind.Tool, key, version, cancellationToken);

    /// <summary>
    /// FR-457: one call of tool <paramref name="key"/> with the request's sample arguments, under §4.107's rules. A blocked
    /// call is 400 <c>TOOL_CALL_BLOCKED</c>; a secret with no value or not confirmed for the host 409 <c>SECRET_REQUIRED</c>; arguments that don't fit the input schema are 400 <c>VALIDATION</c>; any other
    /// outcome (a response of any status, or a failed call) is the result. Every test writes an audit event (no arguments,
    /// headers, body or secret).
    /// </summary>
    public async Task<Result<PackToolTestResultDto>> TestToolAsync(Guid projectId, string key, TestPackToolRequest request, CancellationToken cancellationToken)
    {
        var row = await FindAsync(projectId, db.PackTools, key, cancellationToken);
        if (row.IsFailure)
        {
            return Result.Failure<PackToolTestResultDto>(row.Error!);
        }

        var tool = ToEngine(row.Value);
        if (tool.Tier == ToolTier.Destructive && !request.Confirm)
        {
            return Invalid<PackToolTestResultDto>("confirm", "This tool is destructive: confirm the test, which may change or delete data.");
        }

        var arguments = request.Arguments is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) } given ? given : EmptyObject();
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return Invalid<PackToolTestResultDto>(ArgumentsField, "The arguments must be a JSON object.");
        }

        var packId = row.Value.PackId;
        HttpToolOutcome outcome;
        try
        {
            outcome = await toolCaller.CallAsync(tool, arguments, (names, token) => PackSecretValues.LoadAsync(db, protectors, packId, names, token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Every test is audited, even one that failed in an unexpected way; the caller sees a failed call, not a 500.
            var failed = new HttpToolCallDetail(tool.Method, tool.Url, HttpToolRules.RecordedHeaders(tool.Headers)) { ErrorCode = HttpToolResults.Unreachable };
            outcome = new HttpToolOutcome(HttpToolOutcomeKind.Error, failed) { ErrorCode = HttpToolResults.Unreachable, Message = "The tool call failed." };
        }

        db.AddEvent(
            EventTypes.PackToolTested,
            projectId,
            new
            {
                tool = tool.Key,
                method = tool.Method,
                host = HttpToolRules.ParseUrl(tool.Url).Url?.Host,
                status = outcome.Status,
                durationMs = outcome.Call.DurationMs,
                errorCode = outcome.ErrorCode,
            },
            currentUser.Actor,
            time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        if (outcome.Kind == HttpToolOutcomeKind.Blocked)
        {
            // 400 TOOL_CALL_BLOCKED (address) or 409 SECRET_REQUIRED (a secret with no value, or not confirmed for the host).
            return Result.Failure<PackToolTestResultDto>(new DomainError(outcome.ErrorCode ?? ErrorCodes.ToolCallBlocked, outcome.Message));
        }

        if (outcome.ErrorCode == HttpToolResults.InvalidArguments)
        {
            return Invalid<PackToolTestResultDto>(ArgumentsField, outcome.Message);
        }

        var call = new PackToolCallDto(outcome.Call.Method, outcome.Call.Url, outcome.Call.Headers);
        if (outcome.Kind == HttpToolOutcomeKind.Error)
        {
            return Result.Success(new PackToolTestResultDto(outcome.Status, outcome.Call.DurationMs, null, null, false, outcome.ErrorCode, outcome.Message, call));
        }

        var (body, truncated) = HttpToolResults.Preview(outcome.Body);
        return Result.Success(new PackToolTestResultDto(outcome.Status, outcome.Call.DurationMs, outcome.ContentType, body, truncated, null, null, call));
    }

    /// <summary>FR-455, §4.107: a tool's fields, checked as a whole; the first problem is returned.</summary>
    private static DomainError? Apply(
        PackTool tool, string? title, string? description, JsonElement? inputSchema, string? method, string? url, IReadOnlyDictionary<string, string>? headers, ToolTier? tier)
    {
        var schema = JsonText(inputSchema);
        var verb = method?.Trim().ToUpperInvariant();
        var level = tier ?? (verb is not null && HttpToolRules.Methods.Contains(verb, StringComparer.Ordinal) ? HttpToolRules.MinimumTier(verb) : ToolTier.Write);
        var errors = UserPackComponentChecks.Tool(title, description, schema, verb, url?.Trim(), headers, level);
        if (errors.Count > 0)
        {
            return errors[0];
        }

        tool.Title = title!.Trim();
        tool.Description = description!.Trim();
        tool.InputSchema = schema!;
        tool.Method = verb!;
        tool.Url = url!.Trim();
        tool.Headers = new Dictionary<string, string>(headers ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        tool.Tier = level;
        return null;
    }

    private async Task<Result<PackToolDto>> SavedToolAsync(PackTool tool, CancellationToken cancellationToken)
    {
        if (await SaveAsync(cancellationToken) is { } error)
        {
            return Result.Failure<PackToolDto>(error);
        }

        return Result.Success(ToDto(tool, await AgentToolsAsync(tool.PackId, cancellationToken)));
    }

    /// <summary>The pack's agents with the tools each may call.</summary>
    private async Task<IReadOnlyList<(string Agent, IReadOnlyList<string> Tools)>> AgentToolsAsync(Guid packId, CancellationToken cancellationToken)
    {
        var agents = await db.PackAgents.AsNoTracking().Where(a => a.PackId == packId).Select(a => new { a.Key, a.Tools }).ToListAsync(cancellationToken);
        return [.. agents.Select(a => (a.Key, a.Tools))];
    }

    private static PackToolDto ToDto(PackTool t, IReadOnlyList<(string Agent, IReadOnlyList<string> Tools)> agents)
    {
        var engine = ToEngine(t);
        return new PackToolDto(
            t.Key,
            t.Title,
            t.Description,
            JsonOf(t.InputSchema) ?? EmptyObject(),
            t.Method,
            t.Url,
            t.Headers,
            t.Tier,
            engine.SecretNames,
            [.. agents.Where(a => a.Tools.Contains(t.Key, StringComparer.Ordinal)).Select(a => a.Agent).Order(StringComparer.Ordinal)],
            t.RowVersion);
    }

    private static UserPackTool ToEngine(PackTool t) => new(t.Key, t.Title, t.Description, t.InputSchema, t.Method, t.Url, t.Headers, t.Tier);

    private static JsonElement EmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static Result<T> Invalid<T>(string field, string message) =>
        Result.Failure<T>(new DomainError(ErrorCodes.Validation, message) { Field = field });
}
