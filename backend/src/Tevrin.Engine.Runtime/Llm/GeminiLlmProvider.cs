using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-600: the Gemini API with a Google AI Studio key, sent only in the <c>x-goog-api-key</c> header, never in the URL.
/// <c>POST {BaseUrl}/v1beta/models/{model}:streamGenerateContent?alt=sse</c> (<see cref="GeminiStreamAccumulator"/>), with
/// <c>systemInstruction</c>, <c>contents</c> (roles <c>user</c> and <c>model</c>), <c>generationConfig.maxOutputTokens</c>,
/// function declarations (<c>parametersJsonSchema</c>) and, for a forced final answer,
/// <c>toolConfig.functionCallingConfig.mode: NONE</c>. FR-598: the model's parts of each turn (with their thought
/// signatures) are sent back unchanged on the next turn; a turn restored without them gets the documented placeholder
/// signature on its function calls. Gemini answers a bad key with 400 <c>API_KEY_INVALID</c>, which counts as 401.
/// </summary>
public sealed partial class GeminiLlmProvider(HttpClient http, IOptions<LlmOptions> options) : IHostedLlmProvider, IToolCallingLlmProvider
{
    public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com";

    /// <summary>Gemini's documented placeholder for a function call whose thought signature wasn't kept.</summary>
    public const string SkipThoughtSignature = "skip_thought_signature_validator";

    private const string Name = "Gemini";
    private const string ApiVersion = "v1beta";
    private const int MaxModelPages = 10;

    public LlmProvider Kind => LlmProvider.Gemini;

    private string BaseUrl => LlmHttp.BaseUrl(options.Value, LlmProvider.Gemini, DefaultBaseUrl);

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var apiKey = AnthropicLlmProvider.RequireKey(request, Name);
        var reply = await SendAsync(request, Body(request, Contents(request, [], []), tools: null, forceFinal: false), apiKey, 1, cancellationToken);
        return reply.HasText ? reply.ToCompletion() : throw NoText(reply);
    }

    /// <summary>Gemini models take function declarations.</summary>
    public Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

    public async Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        var request = toolRequest.Request;
        var apiKey = AnthropicLlmProvider.RequireKey(request, Name);
        var declarations = new JsonArray([.. toolRequest.Tools.Select(t => (JsonNode)new JsonObject
        {
            ["name"] = t.Name,
            ["description"] = t.Description,
            ["parametersJsonSchema"] = JsonNode.Parse(t.InputSchema.GetRawText()),
        })]);
        var body = Body(request, Contents(request, toolRequest.SentExchanges, toolRequest.TrailingMessages), declarations, toolRequest.ForceFinalAnswer);
        var reply = await SendAsync(request, body, apiKey, toolRequest.Exchanges.Count + 1, cancellationToken);
        return reply.HasText || reply.Calls.Count > 0 ? reply.ToTurn() : throw NoText(reply);
    }

    /// <summary>FR-78: <c>GET {BaseUrl}/v1beta/models?pageSize=1</c> with the key header.</summary>
    public Task<LlmKeyCheck> CheckKeyAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        return LlmHttp.CheckKeyAsync(http, Name, LlmHttp.Combine(BaseUrl, $"{ApiVersion}/models?pageSize=1"), r => Authorize(r, apiKey.Trim()), options.Value.KeyCheckTimeout, cancellationToken);
    }

    /// <summary>FR-603: <c>GET {BaseUrl}/v1beta/models?pageSize=1000</c>, following <c>nextPageToken</c>: the models that
    /// support <c>generateContent</c> and are chat models (<see cref="LlmHttp.IsChatModelId"/>: no image, speech or live models), ids without the <c>models/</c> prefix, with <c>inputTokenLimit</c> and
    /// <c>outputTokenLimit</c>.</summary>
    public async Task<IReadOnlyList<ProviderListedModel>> ListModelsAsync(string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiKey);
        var models = new List<ProviderListedModel>();
        string? token = null;
        for (var page = 0; page < MaxModelPages; page++)
        {
            var query = token is null ? $"{ApiVersion}/models?pageSize=1000" : $"{ApiVersion}/models?pageSize=1000&pageToken={Uri.EscapeDataString(token)}";
            using var doc = await LlmHttp.GetAsync(http, Name, LlmHttp.Combine(BaseUrl, query), r => Authorize(r, apiKey.Trim()), options.Value.KeyCheckTimeout, cancellationToken);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw LlmHttp.Unreadable(Name, "no model list");
            }

            if (root.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var model in list.EnumerateArray())
                {
                    var methods = model.TryGetProperty("supportedGenerationMethods", out var m) && m.ValueKind == JsonValueKind.Array
                        ? m.EnumerateArray().Select(x => x.GetString()).ToList()
                        : [];
                    if (LlmHttp.String(model, "name") is { Length: > 0 } name && methods.Contains("generateContent")
                        && (name.StartsWith("models/", StringComparison.Ordinal) ? name["models/".Length..] : name) is var id && LlmHttp.IsChatModelId(id))
                    {
                        models.Add(new ProviderListedModel(
                            id,
                            LlmHttp.String(model, "displayName"),
                            AnthropicLlmProvider.PositiveOrNull(model, "inputTokenLimit"),
                            AnthropicLlmProvider.PositiveOrNull(model, "outputTokenLimit")));
                    }
                }
            }

            token = LlmHttp.String(root, "nextPageToken");
            if (string.IsNullOrEmpty(token))
            {
                break;
            }
        }

        return models;
    }

    private JsonObject Body(LlmRequest request, JsonArray contents, JsonArray? tools, bool forceFinal)
    {
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = request.System }) },
            ["contents"] = contents,
        };
        if (tools is not null)
        {
            body["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = tools });
            if (forceFinal)
            {
                body["toolConfig"] = new JsonObject { ["functionCallingConfig"] = new JsonObject { ["mode"] = "NONE" } };
            }
        }

        body["generationConfig"] = new JsonObject { ["maxOutputTokens"] = request.MaxTokens ?? options.Value.MaxOutputTokens };
        return body;
    }

    private static JsonArray Contents(LlmRequest request, IReadOnlyList<LlmToolExchange> exchanges, IReadOnlyList<LlmMessage> trailing)
    {
        var contents = new JsonArray([.. request.Messages.Select(Message)]);
        foreach (var exchange in exchanges)
        {
            JsonArray parts;
            if (exchange.ProviderItems is { Length: > 0 } items && JsonNode.Parse(items) is JsonArray saved)
            {
                parts = saved;
            }
            else
            {
                parts = [];
                if (!string.IsNullOrEmpty(exchange.AssistantText))
                {
                    parts.Add(new JsonObject { ["text"] = exchange.AssistantText });
                }

                foreach (var call in exchange.Calls)
                {
                    var functionCall = new JsonObject { ["name"] = call.Name, ["args"] = JsonNode.Parse(LlmHttp.ObjectOrEmpty(call.ArgumentsJson).GetRawText()) };
                    if (!GeneratedId().IsMatch(call.Id))
                    {
                        functionCall["id"] = call.Id;
                    }

                    parts.Add(new JsonObject { ["functionCall"] = functionCall, ["thoughtSignature"] = SkipThoughtSignature });
                }
            }

            contents.Add(new JsonObject { ["role"] = "model", ["parts"] = parts });
            var responses = new JsonArray();
            foreach (var result in exchange.Results)
            {
                var response = new JsonObject
                {
                    ["name"] = exchange.Calls.FirstOrDefault(c => c.Id == result.CallId)?.Name ?? string.Empty,
                    ["response"] = new JsonObject { [result.IsError ? "error" : "result"] = result.Content },
                };
                if (!GeneratedId().IsMatch(result.CallId))
                {
                    response["id"] = result.CallId;
                }

                responses.Add(new JsonObject { ["functionResponse"] = response });
            }

            contents.Add(new JsonObject { ["role"] = "user", ["parts"] = responses });
        }

        foreach (var message in trailing)
        {
            contents.Add(Message(message));
        }

        return contents;
    }

    private static JsonNode Message(LlmMessage m) => new JsonObject
    {
        ["role"] = m.Role == LlmRole.Assistant ? "model" : "user",
        ["parts"] = new JsonArray(new JsonObject { ["text"] = m.Content }),
    };

    private static void Authorize(HttpRequestMessage request, string apiKey) => request.Headers.Add("x-goog-api-key", apiKey);

    private static LlmProviderException NoText(LlmStreamedMessage reply) =>
        new($"{Name} returned no text (finish reason {reply.StopReason}).", transient: false);

    private Task<LlmStreamedMessage> SendAsync(LlmRequest request, JsonObject body, string apiKey, int turn, CancellationToken cancellationToken) =>
        LlmStream.SendAsync(
            http,
            options.Value,
            Name,
            LlmHttp.Combine(BaseUrl, $"{ApiVersion}/models/{Uri.EscapeDataString(request.Model.Trim())}:streamGenerateContent?alt=sse"),
            body,
            r => Authorize(r, apiKey),
            LlmStreamFormat.Sse,
            new GeminiStreamAccumulator(Name, turn),
            cancellationToken);

    /// <summary>A call id made by <see cref="LlmHttp.CallId"/>, not Gemini's.</summary>
    [GeneratedRegex(@"^call_\d+_\d+$")]
    private static partial Regex GeneratedId();
}
