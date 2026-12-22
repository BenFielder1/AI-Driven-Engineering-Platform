using System.Text.Json;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-599: OpenAI on the Responses API (<c>POST https://api.openai.com/v1/responses</c>, Bearer key), not stored at OpenAI
/// (<c>store: false</c>). The system prompt is the first <c>developer</c> message (§4.134). Cache retention is always
/// asked as <c>prompt_cache_options.ttl: "30m"</c> (D-1.1.0-28); a stable <see cref="LlmRequest.CacheKey"/> is sent as
/// <c>prompt_cache_key</c>.
/// </summary>
public sealed class OpenAiLlmProvider(HttpClient http, IOptions<LlmOptions> options)
    : ResponsesLlmProvider(http, options, LlmProvider.Openai, "OpenAI", DefaultBaseUrl, systemRole: "developer", cacheRetention: "30m")
{
    public const string DefaultBaseUrl = "https://api.openai.com/v1";
}

/// <summary>FR-601: xAI (Grok) on the same Responses wire format (<c>POST https://api.x.ai/v1/responses</c>, Bearer key).
/// The system prompt is the first <c>system</c> message; <see cref="LlmRequest.CacheKey"/> is sent as
/// <c>prompt_cache_key</c>.</summary>
public sealed class XaiLlmProvider(HttpClient http, IOptions<LlmOptions> options)
    : ResponsesLlmProvider(http, options, LlmProvider.Xai, "xAI", DefaultBaseUrl, systemRole: "system", cacheRetention: null)
{
    public const string DefaultBaseUrl = "https://api.x.ai/v1";
}

/// <summary>
/// FR-598, FR-599, FR-601: the shared Responses API client. Every request streams (<c>stream: true</c>, SSE,
/// <see cref="ResponsesStreamAccumulator"/>), isn't stored (<c>store: false</c>) and asks for
/// <c>include: ["reasoning.encrypted_content"]</c>, so the turn's reasoning items can be sent back unchanged before its
/// function calls on the next turn of a tool loop (stateless use). Tools are function tools with <c>strict: false</c>
/// (the repo tools' schemas aren't strict-mode schemas); a forced final answer sends <c>tool_choice: "none"</c> with the
/// same tools, so the request prefix stays the same.
/// </summary>
public abstract class ResponsesLlmProvider : IHostedLlmProvider, IToolCallingLlmProvider
{
    private readonly HttpClient _http;
    private readonly IOptions<LlmOptions> _options;
    private readonly string _name;
    private readonly string _fixedBaseUrl;
    private readonly string _systemRole;
    private readonly string? _cacheRetention;

    private protected ResponsesLlmProvider(
        HttpClient http, IOptions<LlmOptions> options, LlmProvider kind, string name, string fixedBaseUrl, string systemRole, string? cacheRetention)
    {
        _http = http;
        _options = options;
        Kind = kind;
        _name = name;
        _fixedBaseUrl = fixedBaseUrl;
        _systemRole = systemRole;
        _cacheRetention = cacheRetention;
    }

    public LlmProvider Kind { get; }

    private string BaseUrl => LlmHttp.BaseUrl(_options.Value, Kind, _fixedBaseUrl);

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var apiKey = AnthropicLlmProvider.RequireKey(request, _name);
        var reply = await SendAsync(Body(request, Input(request, [], []), tools: null, forceFinal: false), apiKey, turn: 1, cancellationToken);
        return reply.HasText ? reply.ToCompletion() : throw NoText(reply);
    }

    /// <summary>Responses models take function tools.</summary>
    public Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    /// <summary>
    /// FR-71, FR-598: one turn. Each earlier exchange is its reasoning items (unchanged), an <c>assistant</c> message with its
    /// text, one <c>function_call</c> item per call (<c>call_id</c>, <c>name</c>, <c>arguments</c>) and one
    /// <c>function_call_output</c> item per result.
    /// </summary>
    public async Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        var request = toolRequest.Request;
        var apiKey = AnthropicLlmProvider.RequireKey(request, _name);
        var tools = toolRequest.Tools
            .Select(t => (object)new { type = "function", name = t.Name, description = t.Description, parameters = t.InputSchema, strict = false })
            .ToArray();
        var body = Body(request, Input(request, toolRequest.SentExchanges, toolRequest.TrailingMessages), tools, toolRequest.ForceFinalAnswer);
        var reply = await SendAsync(body, apiKey, toolRequest.Exchanges.Count + 1, cancellationToken);
        return reply.HasText || reply.Calls.Count > 0 ? reply.ToTurn() : throw NoText(reply);
    }

    /// <summary>FR-78: <c>GET {BaseUrl}/models</c> with the Bearer key.</summary>
    public Task<LlmKeyCheck> CheckKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        return LlmHttp.CheckKeyAsync(_http, _name, LlmHttp.Combine(BaseUrl, "models"), r => LlmHttp.Bearer(r, apiKey.Trim()), _options.Value.KeyCheckTimeout, cancellationToken);
    }

    /// <summary>FR-603: <c>GET {BaseUrl}/models</c>: each entry's <c>id</c>, chat models only (the list gives no capabilities,
    /// so <see cref="LlmHttp.IsChatModelId"/> leaves out embedding, image, audio and similar models).</summary>
    public async Task<IReadOnlyList<ProviderListedModel>> ListModelsAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        using var doc = await LlmHttp.GetAsync(_http, _name, LlmHttp.Combine(BaseUrl, "models"), r => LlmHttp.Bearer(r, apiKey.Trim()), _options.Value.KeyCheckTimeout, cancellationToken);
        return ChatCompletionsLlmProvider.ReadModelList(doc.RootElement, _name, (_, id) => LlmHttp.IsChatModelId(id) ? new ProviderListedModel(id) : null);
    }

    private object Body(LlmRequest request, List<object> input, object[]? tools, bool forceFinal) => new
    {
        model = request.Model,
        input,
        tools,
        toolChoice = forceFinal && tools is not null ? "none" : null,
        maxOutputTokens = request.MaxTokens ?? _options.Value.MaxOutputTokens,
        stream = true,
        store = false,
        include = new[] { "reasoning.encrypted_content" },
        promptCacheKey = request.CacheKey,
        promptCacheOptions = _cacheRetention is null ? null : new { ttl = _cacheRetention },
    };

    private List<object> Input(LlmRequest request, IReadOnlyList<LlmToolExchange> exchanges, IReadOnlyList<LlmMessage> trailing)
    {
        var input = new List<object> { new { role = _systemRole, content = request.System } };
        input.AddRange(request.Messages.Select(Message));
        foreach (var exchange in exchanges)
        {
            if (exchange.ProviderItems is { Length: > 0 } items)
            {
                using var doc = JsonDocument.Parse(items);
                input.AddRange(doc.RootElement.EnumerateArray().Select(item => (object)item.Clone()));
            }

            if (!string.IsNullOrEmpty(exchange.AssistantText))
            {
                input.Add(new { role = "assistant", content = exchange.AssistantText });
            }

            input.AddRange(exchange.Calls.Select(c => (object)new { type = "function_call", callId = c.Id, name = c.Name, arguments = c.ArgumentsJson }));
            input.AddRange(exchange.Results.Select(r => (object)new { type = "function_call_output", callId = r.CallId, output = r.Content }));
        }

        input.AddRange(trailing.Select(Message));
        return input;
    }

    private static object Message(LlmMessage m) => new { role = m.Role == LlmRole.Assistant ? "assistant" : "user", content = m.Content };

    /// <summary>A reply with no text and no calls: a refusal or an empty answer, both permanent.</summary>
    private LlmProviderException NoText(LlmStreamedMessage reply) =>
        new(reply.Refusal is { } refusal ? $"{_name} refused the request: {refusal}" : $"{_name} returned no text.", transient: false);

    private Task<LlmStreamedMessage> SendAsync(object body, string apiKey, int turn, CancellationToken cancellationToken) =>
        LlmStream.SendAsync(
            _http,
            _options.Value,
            _name,
            LlmHttp.Combine(BaseUrl, "responses"),
            body,
            r => LlmHttp.Bearer(r, apiKey),
            LlmStreamFormat.Sse,
            new ResponsesStreamAccumulator(_name, turn),
            cancellationToken);
}
