using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>FR-601: Mistral on Chat Completions (<c>POST https://api.mistral.ai/v1/chat/completions</c>, Bearer key). The
/// models list keeps the chat models that call functions (<c>capabilities.completion_chat</c> and
/// <c>capabilities.function_calling</c> not false, and a chat model id, FR-603).</summary>
public sealed class MistralLlmProvider(HttpClient http, IOptions<LlmOptions> options)
    : ChatCompletionsLlmProvider(http, options, LlmProvider.Mistral, "Mistral", DefaultBaseUrl, keyCheckPath: "models")
{
    public const string DefaultBaseUrl = "https://api.mistral.ai/v1";

    private protected override bool TakesUserAfterTool(string model) => false;

    private protected override ProviderListedModel? ReadModel(JsonElement model, string id) =>
        !LlmHttp.IsChatModelId(id) || IsFalse(model, "completion_chat") || IsFalse(model, "function_calling")
            ? null
            : new ProviderListedModel(id, LlmHttp.String(model, "name"), AnthropicLlmProvider.PositiveOrNull(model, "max_context_length"));

    private static bool IsFalse(JsonElement model, string capability) =>
        model.TryGetProperty("capabilities", out var capabilities) && capabilities.ValueKind == JsonValueKind.Object
        && capabilities.TryGetProperty(capability, out var value) && value.ValueKind == JsonValueKind.False;
}

/// <summary>
/// FR-601: OpenRouter on Chat Completions (<c>POST https://openrouter.ai/api/v1/chat/completions</c>, Bearer key). Every
/// request asks <c>provider: { require_parameters: true }</c>, so it is only routed to endpoints that support every
/// parameter sent. The key is checked with <c>GET /key</c> (the models list needs no key); the models list keeps the
/// models whose <c>supported_parameters</c> include <c>tools</c> (FR-603) and gives each one's context, output limit and
/// prices (USD per token, converted to per million).
/// </summary>
public sealed class OpenRouterLlmProvider(HttpClient http, IOptions<LlmOptions> options)
    : ChatCompletionsLlmProvider(http, options, LlmProvider.Openrouter, "OpenRouter", DefaultBaseUrl, keyCheckPath: "key")
{
    public const string DefaultBaseUrl = "https://openrouter.ai/api/v1";

    private protected override bool TakesUserAfterTool(string model) => !model.StartsWith("mistralai/", StringComparison.OrdinalIgnoreCase);

    private protected override object? Routing => new { requireParameters = true };

    /// <summary>FR-605: usage accounting, so each answer's <c>usage.cost</c> gives what the request cost (§4.133: OpenRouter's
    /// prices come from its API).</summary>
    private protected override object? UsageAccounting => new { include = true };

    private protected override ProviderListedModel? ReadModel(JsonElement model, string id) => !SupportsTools(model) ? null : new(
        id,
        LlmHttp.String(model, "name"),
        AnthropicLlmProvider.PositiveOrNull(model, "context_length"),
        AnthropicLlmProvider.PositiveOrNull(model, "top_provider", "max_completion_tokens"),
        model.TryGetProperty("pricing", out var pricing) ? Price(pricing) : null);

    private static bool SupportsTools(JsonElement model) =>
        model.TryGetProperty("supported_parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array
        && parameters.EnumerateArray().Any(p => p.ValueKind == JsonValueKind.String && p.GetString() == "tools");

    /// <summary>OpenRouter prices are strings in USD per token: <c>prompt</c>, <c>completion</c>, <c>input_cache_read</c>,
    /// <c>input_cache_write</c>. Converted to USD per million tokens; no prompt or completion price: <c>null</c> (unknown).</summary>
    internal static ModelRate? Price(JsonElement pricing)
    {
        decimal? PerMillion(string name) =>
            LlmHttp.String(pricing, name) is { } text && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var perToken) && perToken >= 0
                ? perToken * 1_000_000m
                : null;

        return PerMillion("prompt") is { } input && PerMillion("completion") is { } output
            ? new ModelRate(null, input, PerMillion("input_cache_read") ?? input, output, PerMillion("input_cache_write"))
            : null;
    }
}

/// <summary>
/// FR-598, FR-601: the shared Chat Completions client (Mistral, OpenRouter): the system prompt is the first message,
/// <c>max_tokens</c> caps the output, every request streams (<see cref="ChatCompletionsStreamAccumulator"/>). Tools are
/// function tools; each earlier exchange is an <c>assistant</c> message with <c>tool_calls</c> (and OpenRouter's
/// <c>reasoning_details</c>, unchanged) followed by one <c>tool</c> message per result. A forced final answer sends
/// <c>tool_choice: "none"</c>.
/// </summary>
public abstract class ChatCompletionsLlmProvider : IHostedLlmProvider, IToolCallingLlmProvider
{
    private readonly HttpClient _http;
    private readonly IOptions<LlmOptions> _options;
    private readonly string _name;
    private readonly string _fixedBaseUrl;
    private readonly string _keyCheckPath;

    private protected ChatCompletionsLlmProvider(HttpClient http, IOptions<LlmOptions> options, LlmProvider kind, string name, string fixedBaseUrl, string keyCheckPath)
    {
        _http = http;
        _options = options;
        Kind = kind;
        _name = name;
        _fixedBaseUrl = fixedBaseUrl;
        _keyCheckPath = keyCheckPath;
    }

    public LlmProvider Kind { get; }

    /// <summary>The provider's routing preferences (<c>provider</c>), or <c>null</c>.</summary>
    private protected virtual object? Routing => null;

    /// <summary>The provider's usage accounting request (<c>usage</c>), or <c>null</c>.</summary>
    private protected virtual object? UsageAccounting => null;

    /// <summary>FR-632: whether <paramref name="model"/> takes a <c>user</c> message straight after a <c>tool</c> message
    /// (Mistral's models reject that order).</summary>
    private protected virtual bool TakesUserAfterTool(string model) => true;

    private string BaseUrl => LlmHttp.BaseUrl(_options.Value, Kind, _fixedBaseUrl);

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var apiKey = AnthropicLlmProvider.RequireKey(request, _name);
        var reply = await SendAsync(Body(request, Messages(request, [], []), tools: null, forceFinal: false), apiKey, turn: 1, cancellationToken);
        return reply.HasText ? reply.ToCompletion() : throw NoText(reply);
    }

    /// <summary>Chat Completions models take function tools.</summary>
    public Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public async Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        var request = toolRequest.Request;
        var apiKey = AnthropicLlmProvider.RequireKey(request, _name);
        var tools = toolRequest.Tools
            .Select(t => (object)new { type = "function", function = new { name = t.Name, description = t.Description, parameters = t.InputSchema } })
            .ToArray();
        var body = Body(request, Messages(request, toolRequest.SentExchanges, toolRequest.TrailingMessages), tools, toolRequest.ForceFinalAnswer);
        var reply = await SendAsync(body, apiKey, toolRequest.Exchanges.Count + 1, cancellationToken);
        return reply.HasText || reply.Calls.Count > 0 ? reply.ToTurn() : throw NoText(reply);
    }

    /// <summary>FR-78: <c>GET {BaseUrl}/{models|key}</c> with the Bearer key.</summary>
    public Task<LlmKeyCheck> CheckKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        return LlmHttp.CheckKeyAsync(_http, _name, LlmHttp.Combine(BaseUrl, _keyCheckPath), r => LlmHttp.Bearer(r, apiKey.Trim()), _options.Value.KeyCheckTimeout, cancellationToken);
    }

    /// <summary>FR-603: <c>GET {BaseUrl}/models</c> with the Bearer key.</summary>
    public async Task<IReadOnlyList<ProviderListedModel>> ListModelsAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        using var doc = await LlmHttp.GetAsync(_http, _name, LlmHttp.Combine(BaseUrl, "models"), r => LlmHttp.Bearer(r, apiKey.Trim()), _options.Value.KeyCheckTimeout, cancellationToken);
        return ReadModelList(doc.RootElement, _name, ReadModel);
    }

    /// <summary>A <c>{"data":[{"id":…}]}</c> models list; <paramref name="read"/> maps an entry (<c>null</c>: left out).</summary>
    internal static IReadOnlyList<ProviderListedModel> ReadModelList(JsonElement root, string providerName, Func<JsonElement, string, ProviderListedModel?>? read = null)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            throw LlmHttp.Unreadable(providerName, "no model list");
        }

        var models = new List<ProviderListedModel>();
        foreach (var entry in data.EnumerateArray())
        {
            if (LlmHttp.String(entry, "id") is { Length: > 0 } id && (read is null ? new ProviderListedModel(id) : read(entry, id)) is { } model)
            {
                models.Add(model);
            }
        }

        return models;
    }

    /// <summary>One models-list entry (default: its id).</summary>
    private protected virtual ProviderListedModel? ReadModel(JsonElement model, string id) => new(id);

    private object Body(LlmRequest request, List<object> messages, object[]? tools, bool forceFinal) => new
    {
        model = request.Model,
        messages,
        tools,
        toolChoice = forceFinal && tools is not null ? "none" : null,
        maxTokens = request.MaxTokens ?? _options.Value.MaxOutputTokens,
        stream = true,
        provider = Routing,
        usage = UsageAccounting,
    };

    private List<object> Messages(LlmRequest request, IReadOnlyList<LlmToolExchange> exchanges, IReadOnlyList<LlmMessage> trailing)
    {
        var messages = new List<object> { new { role = "system", content = request.System } };
        messages.AddRange(request.Messages.Select(Message));
        if (exchanges.Count > 0 && trailing.Count > 0 && trailing[0].Role == LlmRole.User && !TakesUserAfterTool(request.Model))
        {
            // FR-632: the hand-off prompt goes in the newest tool message.
            var last = exchanges[^1];
            exchanges = [.. exchanges.SkipLast(1), last with { Results = [.. last.Results.SkipLast(1), last.Results[^1] with { Content = $"{last.Results[^1].Content}\n\n{trailing[0].Content}" }] }];
            trailing = [.. trailing.Skip(1)];
        }

        foreach (var exchange in exchanges)
        {
            JsonElement? reasoning = null;
            if (exchange.ProviderItems is { Length: > 0 } items)
            {
                using var doc = JsonDocument.Parse(items);
                reasoning = doc.RootElement.Clone();
            }

            messages.Add(new
            {
                role = "assistant",
                content = string.IsNullOrEmpty(exchange.AssistantText) ? null : exchange.AssistantText,
                toolCalls = exchange.Calls.Select(c => new { id = c.Id, type = "function", function = new { name = c.Name, arguments = c.ArgumentsJson } }).ToArray(),
                reasoningDetails = reasoning,
            });
            messages.AddRange(exchange.Results.Select(r => (object)new { role = "tool", toolCallId = r.CallId, content = r.Content }));
        }

        messages.AddRange(trailing.Select(Message));
        return messages;
    }

    private static object Message(LlmMessage m) => new { role = m.Role == LlmRole.Assistant ? "assistant" : "user", content = m.Content };

    private LlmProviderException NoText(LlmStreamedMessage reply) =>
        new(reply.Refusal is { } refusal ? $"{_name} refused the request: {refusal}" : $"{_name} returned no text.", transient: false);

    private Task<LlmStreamedMessage> SendAsync(object body, string apiKey, int turn, CancellationToken cancellationToken) =>
        LlmStream.SendAsync(
            _http,
            _options.Value,
            _name,
            LlmHttp.Combine(BaseUrl, "chat/completions"),
            body,
            r => LlmHttp.Bearer(r, apiKey),
            LlmStreamFormat.Sse,
            new ChatCompletionsStreamAccumulator(_name, turn),
            cancellationToken);
}
