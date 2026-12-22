using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// Anthropic Messages API (FR-22, FR-598): <c>POST {BaseUrl}/v1/messages</c> with <c>x-api-key</c> and
/// <c>anthropic-version: 2023-06-01</c>, streamed (FR-161, <c>stream: true</c>, <see cref="AnthropicStreamAccumulator"/>).
/// Text blocks of the reply are concatenated. Usage counts cache reads and cache writes (FR-598). With
/// <see cref="LlmRequest.SystemParts"/> the system prompt is one block per part, each with a cache marker (§4.134).
/// </summary>
public sealed class AnthropicLlmProvider(HttpClient http, IOptions<LlmOptions> options) : IHostedLlmProvider, IToolCallingLlmProvider
{
    public const string DefaultBaseUrl = "https://api.anthropic.com";
    public const string ApiVersion = "2023-06-01";

    /// <summary>FR-634: the <c>anthropic-beta</c> value of context editing.</summary>
    public const string ContextManagementBeta = "context-management-2025-06-27";

    private const string Name = "Anthropic";

    /// <summary>The most pages of the models list read for one key (1,000 models a page).</summary>
    private const int MaxModelPages = 10;

    public LlmProvider Kind => LlmProvider.Anthropic;

    private string BaseUrl => LlmHttp.BaseUrl(options.Value, LlmProvider.Anthropic, DefaultBaseUrl);

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var apiKey = RequireKey(request, Name);
        var body = new
        {
            model = request.Model,
            maxTokens = request.MaxTokens ?? options.Value.MaxOutputTokens,
            stream = true,
            system = System(request),
            messages = Marked(request, [.. request.Messages.Select(m => (object)new { role = Role(m.Role), content = m.Content })]),
        };

        var reply = await SendAsync(body, apiKey, turn: 1, cancellationToken);
        return reply.ToCompletion();
    }

    /// <summary>Every Anthropic Messages model takes tools.</summary>
    public Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    /// <summary>
    /// FR-71: one Messages turn with <c>tools</c> (<c>name</c>, <c>description</c>, <c>input_schema</c>). Each earlier exchange
    /// is an <c>assistant</c> message (its text and <c>tool_use</c> blocks) followed by a <c>user</c> message of
    /// <c>tool_result</c> blocks (<c>tool_use_id</c>, <c>content</c>, <c>is_error</c>). A forced final answer sends
    /// <c>tool_choice: {"type":"none"}</c>. The reply's <c>tool_use</c> blocks are the calls; its text blocks the text.
    /// FR-634: trimmed exchanges are sent whole and cleared by Anthropic (<see cref="ContextManagement"/>), since editing them
    /// here would invalidate the model's preserved thinking.
    /// </summary>
    public async Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        var request = toolRequest.Request;
        var apiKey = RequireKey(request, Name);
        var messages = request.Messages.Select(m => (object)new { role = Role(m.Role), content = m.Content }).ToList();
        foreach (var exchange in toolRequest.Exchanges)
        {
            var blocks = new List<object>();
            if (!string.IsNullOrEmpty(exchange.AssistantText))
            {
                blocks.Add(new { type = "text", text = exchange.AssistantText });
            }

            blocks.AddRange(exchange.Calls.Select(c => (object)new { type = "tool_use", id = c.Id, name = c.Name, input = LlmHttp.ObjectOrEmpty(c.ArgumentsJson) }));
            messages.Add(new { role = "assistant", content = blocks });
            messages.Add(new
            {
                role = "user",
                content = exchange.Results.Select(r => new { type = "tool_result", toolUseId = r.CallId, content = r.Content, isError = r.IsError }).ToArray(),
            });
        }

        messages.AddRange(toolRequest.TrailingMessages.Select(m => (object)new { role = Role(m.Role), content = m.Content }));

        var body = new
        {
            model = request.Model,
            maxTokens = request.MaxTokens ?? options.Value.MaxOutputTokens,
            stream = true,
            system = System(request),
            messages = Marked(request, messages),
            tools = toolRequest.Tools.Select(t => new { name = t.Name, description = t.Description, inputSchema = t.InputSchema }).ToArray(),
            toolChoice = toolRequest.ForceFinalAnswer ? new { type = "none" } : null,
            contextManagement = ContextManagement(toolRequest),
        };

        var reply = await SendAsync(body, apiKey, toolRequest.Exchanges.Count + 1, cancellationToken, toolRequest.TrimmedExchanges > 0 ? ContextManagementBeta : null);
        return reply.ToTurn();
    }

    /// <summary>FR-78: <c>GET {BaseUrl}/v1/models?limit=1</c> with the key.</summary>
    public Task<LlmKeyCheck> CheckKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        return LlmHttp.CheckKeyAsync(http, Name, LlmHttp.Combine(BaseUrl, "v1/models?limit=1"), r => Authorize(r, apiKey.Trim()), options.Value.KeyCheckTimeout, cancellationToken);
    }

    /// <summary>FR-603: <c>GET {BaseUrl}/v1/models?limit=1000</c>, following <c>has_more</c> / <c>last_id</c>; each entry's
    /// <c>id</c>, <c>display_name</c>, and <c>max_tokens</c> / <c>max_input_tokens</c> where given.</summary>
    public async Task<IReadOnlyList<ProviderListedModel>> ListModelsAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        var models = new List<ProviderListedModel>();
        string? after = null;
        for (var page = 0; page < MaxModelPages; page++)
        {
            var query = after is null ? "v1/models?limit=1000" : $"v1/models?limit=1000&after_id={Uri.EscapeDataString(after)}";
            using var doc = await LlmHttp.GetAsync(http, Name, LlmHttp.Combine(BaseUrl, query), r => Authorize(r, apiKey.Trim()), options.Value.KeyCheckTimeout, cancellationToken);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                throw LlmHttp.Unreadable(Name, "no model list");
            }

            foreach (var model in data.EnumerateArray())
            {
                if (LlmHttp.String(model, "id") is { Length: > 0 } id)
                {
                    models.Add(new ProviderListedModel(id, LlmHttp.String(model, "display_name"), PositiveOrNull(model, "max_input_tokens"), PositiveOrNull(model, "max_tokens")));
                }
            }

            after = LlmHttp.String(root, "last_id");
            if (!(root.TryGetProperty("has_more", out var more) && more.ValueKind == JsonValueKind.True) || after is null)
            {
                break;
            }
        }

        return models;
    }

    internal static string RequireKey(LlmRequest request, string providerName) =>
        string.IsNullOrWhiteSpace(request.ApiKey)
            ? throw new LlmProviderException($"{providerName} is not configured: no API key.", transient: false, errorCode: EngineErrorCodes.ProviderNotConfigured)
            : request.ApiKey.Trim();

    internal static int? PositiveOrNull(JsonElement element, params string[] path) => LlmHttp.Int(element, path) is > 0 and var value ? value : null;

    /// <summary>
    /// FR-634: clears the tool results of the first <see cref="LlmToolRequest.TrimmedExchanges"/> exchanges on Anthropic's
    /// side: keep as many tool uses as were made after the boundary. The API is stateless, so it is sent on every request
    /// from then on, and as the count grows with the conversation the same results stay cleared. <c>null</c>: nothing trimmed.
    /// </summary>
    private static object? ContextManagement(LlmToolRequest toolRequest)
    {
        if (toolRequest.TrimmedExchanges <= 0)
        {
            return null;
        }

        var kept = new { type = "tool_uses", value = toolRequest.Exchanges.Skip(toolRequest.TrimmedExchanges).Sum(e => e.Calls.Count) };
        return new { edits = new[] { new { type = "clear_tool_uses_20250919", trigger = kept, keep = kept } } };
    }

    private static string Role(LlmRole role) => role == LlmRole.Assistant ? "assistant" : "user";

    /// <summary>
    /// The system prompt: one string, or (§4.134) one text block per part, the last ones with an ephemeral cache marker as
    /// <see cref="CacheMarkers"/> allows.
    /// </summary>
    private static object System(LlmRequest request)
    {
        if (request.SystemParts is not { Count: > 0 } parts)
        {
            return request.System;
        }

        var marked = CacheMarkers.SystemBlocks(parts.Count, request.FirstMessageStable);
        return parts
            .Select((p, i) => i >= parts.Count - marked
                ? (object)new { type = "text", text = p, cacheControl = Ephemeral }
                : new { type = "text", text = p })
            .ToArray();
    }

    private static readonly object Ephemeral = new { type = "ephemeral" };

    /// <summary>
    /// FR-604, §4.134: a laid-out request's (<see cref="LlmRequest.SystemParts"/> set) messages with cache markers on the
    /// stable first message (<see cref="LlmRequest.FirstMessageStable"/>) and on the newest message (its last block). A
    /// request that isn't laid out is sent unmarked.
    /// </summary>
    private static List<object> Marked(LlmRequest request, List<object> messages)
    {
        if (request.SystemParts is not { Count: > 0 } || messages.Count == 0)
        {
            return messages;
        }

        if (request.FirstMessageStable)
        {
            messages[0] = WithMarker(messages[0]);
        }

        if (!request.FirstMessageStable || messages.Count > 1)
        {
            messages[^1] = WithMarker(messages[^1]);
        }

        return messages;
    }

    /// <summary>The message with a cache marker on its last content block (a string content becomes one text block).</summary>
    private static JsonObject WithMarker(object message)
    {
        var node = JsonSerializer.SerializeToNode(message, LlmHttp.Json)!.AsObject();
        if (node["content"] is JsonArray { Count: > 0 } blocks)
        {
            blocks[^1]!.AsObject()["cache_control"] = new JsonObject { ["type"] = "ephemeral" };
        }
        else
        {
            var text = node["content"]?.GetValue<string>() ?? string.Empty;
            node["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text, ["cache_control"] = new JsonObject { ["type"] = "ephemeral" } });
        }

        return node;
    }

    /// <summary>
    /// FR-604, §4.134: where an Anthropic request's cache markers go (at most <see cref="Max"/>): one on the newest message,
    /// one on a stable first message when it isn't also the newest, and the rest on the last system blocks (parts 2 to 4).
    /// </summary>
    internal static class CacheMarkers
    {
        /// <summary>Anthropic's limit on <c>cache_control</c> blocks in one request.</summary>
        public const int Max = 4;

        /// <summary>
        /// How many of the last <paramref name="systemParts"/> system blocks get a marker: the newest message always has one
        /// and a stable first message its own, so the system blocks get the rest. It never depends on the turn, so the system
        /// blocks are byte-identical on every turn.
        /// </summary>
        public static int SystemBlocks(int systemParts, bool firstMessageStable) =>
            Math.Clamp(Max - (firstMessageStable ? 2 : 1), 0, systemParts);
    }

    private static void Authorize(HttpRequestMessage request, string apiKey)
    {
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", ApiVersion);
    }

    private Task<LlmStreamedMessage> SendAsync(object body, string apiKey, int turn, CancellationToken cancellationToken, string? beta = null) =>
        LlmStream.SendAsync(
            http,
            options.Value,
            Name,
            LlmHttp.Combine(BaseUrl, "v1/messages"),
            body,
            r =>
            {
                Authorize(r, apiKey);
                if (beta is not null)
                {
                    r.Headers.Add("anthropic-beta", beta);
                }
            },
            LlmStreamFormat.Sse,
            new AnthropicStreamAccumulator(Name, turn),
            cancellationToken);
}
