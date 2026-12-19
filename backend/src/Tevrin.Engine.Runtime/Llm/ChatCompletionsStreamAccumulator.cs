using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// Chat Completions streaming (FR-161, FR-601: Mistral and OpenRouter; usage arrives in the last chunks): <c>data:</c> chunks with
/// <c>choices[0].delta.content</c> (and <c>refusal</c>), <c>delta.tool_calls[]</c> keyed by <c>index</c> (the id and name in the
/// first delta, <c>function.arguments</c> in pieces), <c>choices[0].finish_reason</c>, a last chunk with <c>usage</c> and empty
/// <c>choices</c>, then <c>data: [DONE]</c>. A chunk with <c>error</c> fails the call (transient). FR-598: cached input is
/// <c>usage.prompt_tokens_details.cached_tokens</c> (and cache writes <c>cache_write_tokens</c> where reported); OpenRouter's
/// <c>delta.reasoning_details</c> are merged by <c>index</c> and kept as the turn's provider items, sent back unchanged on the
/// assistant message of the next turn.
/// </summary>
internal sealed class ChatCompletionsStreamAccumulator(string providerName, int turn) : ILlmStreamAccumulator
{
    private readonly StringBuilder _text = new();
    private readonly StringBuilder _refusal = new();
    private readonly SortedDictionary<int, ToolCallParts> _calls = [];
    private readonly SortedDictionary<int, JsonObject> _reasoning = [];
    private bool _hasText;
    private int _inputTokens;
    private int _cachedTokens;
    private int _cacheWriteTokens;
    private int _outputTokens;
    private string? _finishReason;
    private bool _usageSeen;
    private decimal? _cost;

    /// <summary>
    /// FR-161: a <c>finish_reason</c> alone isn't the end: the usage chunk (or <c>[DONE]</c>) must follow, else a stream that
    /// drops right after <c>finish_reason</c> would be taken as complete with no token usage.
    /// </summary>
    public bool Completed => _finishReason is not null && (_usageSeen || Ended);

    public bool Ended { get; private set; }

    public bool HasOutput => _text.Length > 0 || _refusal.Length > 0 || _calls.Count > 0;

    public void Add(string data)
    {
        if (data.Trim() == "[DONE]")
        {
            Ended = true;
            return;
        }

        using var doc = LlmStream.Parse(providerName, data);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
        {
            var detail = LlmHttp.ErrorDetail(root.GetRawText());
            throw new LlmProviderException(detail is null ? $"{providerName} sent a stream error." : $"{providerName} sent a stream error: {detail}", transient: true);
        }

        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            _inputTokens = LlmHttp.Int(usage, "prompt_tokens");
            _cachedTokens = LlmHttp.Int(usage, "prompt_tokens_details", "cached_tokens");
            _cacheWriteTokens = LlmHttp.Int(usage, "prompt_tokens_details", "cache_write_tokens");
            _outputTokens = LlmHttp.Int(usage, "completion_tokens");
            _cost = Cost(usage);
            _usageSeen = true;
        }

        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
        {
            return;
        }

        var choice = choices[0];
        if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
        {
            if (LlmHttp.String(delta, "content") is { } content)
            {
                _hasText = true;
                _text.Append(content);
            }

            if (LlmHttp.String(delta, "refusal") is { } refusal)
            {
                _refusal.Append(refusal);
            }

            if (delta.TryGetProperty("reasoning_details", out var details) && details.ValueKind == JsonValueKind.Array)
            {
                MergeReasoning(details);
            }

            if (delta.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in toolCalls.EnumerateArray())
                {
                    var index = LlmHttp.Int(part, "index");
                    if (!_calls.TryGetValue(index, out var call))
                    {
                        call = new ToolCallParts();
                        _calls[index] = call;
                    }

                    call.Id ??= LlmHttp.String(part, "id");
                    if (part.TryGetProperty("function", out var function))
                    {
                        if (LlmHttp.String(function, "name") is { Length: > 0 } name)
                        {
                            call.Name = name;
                        }

                        if (LlmHttp.String(function, "arguments") is { } arguments)
                        {
                            call.Arguments.Append(arguments);
                        }
                    }
                }
            }
        }

        if (LlmHttp.String(choice, "finish_reason") is { } finish)
        {
            _finishReason = finish;
        }
    }

    public LlmStreamedMessage Result()
    {
        var calls = new List<LlmToolCall>();
        foreach (var call in _calls.Values)
        {
            calls.Add(new LlmToolCall(call.Id ?? LlmHttp.CallId(turn, calls.Count + 1), call.Name ?? string.Empty, LlmStream.ToolArguments(call.Arguments.ToString())));
        }

        return new LlmStreamedMessage(
            _text.ToString(),
            calls,
            _inputTokens,
            _outputTokens,
            _finishReason ?? "unknown",
            _hasText,
            _refusal.Length == 0 ? null : _refusal.ToString())
        {
            CachedInputTokens = _cachedTokens,
            CacheWriteTokens = _cacheWriteTokens,
            ProviderItems = _reasoning.Count == 0 ? null : new JsonArray([.. _reasoning.Values]).ToJsonString(),
            ProviderCost = _cost,
        };
    }

    /// <summary>FR-605: OpenRouter's <c>usage.cost</c>, what the request cost in USD (credits); <c>null</c> when absent or
    /// not a number of zero or more.</summary>
    internal static decimal? Cost(JsonElement usage) =>
        usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("cost", out var cost) && cost.ValueKind == JsonValueKind.Number
            && cost.TryGetDecimal(out var value) && value >= 0
            ? value
            : null;

    public LlmStreamedMessage FromJson(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("choices", out var choices)
            || choices.ValueKind != JsonValueKind.Array
            || choices.GetArrayLength() == 0)
        {
            throw LlmHttp.Unreadable(providerName, "no choices");
        }

        var choice = choices[0];
        var message = choice.TryGetProperty("message", out var m) ? m : default;
        var calls = new List<LlmToolCall>();
        if (message.ValueKind == JsonValueKind.Object && message.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
        {
            foreach (var call in toolCalls.EnumerateArray())
            {
                var function = call.TryGetProperty("function", out var f) ? f : default;
                calls.Add(new LlmToolCall(
                    LlmHttp.String(call, "id") ?? LlmHttp.CallId(turn, calls.Count + 1),
                    LlmHttp.String(function, "name") ?? string.Empty,
                    LlmHttp.String(function, "arguments") ?? "{}"));
            }
        }

        var text = LlmHttp.String(message, "content");
        var reasoning = message.ValueKind == JsonValueKind.Object && message.TryGetProperty("reasoning_details", out var details)
            && details.ValueKind == JsonValueKind.Array && details.GetArrayLength() > 0
            ? details.GetRawText()
            : null;
        return new LlmStreamedMessage(
            text ?? string.Empty,
            calls,
            LlmHttp.Int(root, "usage", "prompt_tokens"),
            LlmHttp.Int(root, "usage", "completion_tokens"),
            LlmHttp.String(choice, "finish_reason") ?? "unknown",
            text is not null,
            LlmHttp.String(message, "refusal"))
        {
            CachedInputTokens = LlmHttp.Int(root, "usage", "prompt_tokens_details", "cached_tokens"),
            CacheWriteTokens = LlmHttp.Int(root, "usage", "prompt_tokens_details", "cache_write_tokens"),
            ProviderItems = reasoning,
            ProviderCost = root.TryGetProperty("usage", out var usage) ? Cost(usage) : null,
        };
    }

    /// <summary>Streamed reasoning details come in pieces keyed by <c>index</c>: their <c>text</c>, <c>summary</c> and
    /// <c>data</c> strings are joined, other fields take the latest value.</summary>
    private void MergeReasoning(JsonElement details)
    {
        foreach (var part in details.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var index = part.TryGetProperty("index", out var i) && i.TryGetInt32(out var n) ? n : _reasoning.Count;
            if (!_reasoning.TryGetValue(index, out var merged))
            {
                merged = [];
                _reasoning[index] = merged;
            }

            foreach (var property in part.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (property.Name is "text" or "summary" or "data" && property.Value.ValueKind == JsonValueKind.String
                    && merged[property.Name] is JsonValue previous && previous.TryGetValue<string>(out var soFar))
                {
                    merged[property.Name] = soFar + property.Value.GetString();
                }
                else
                {
                    merged[property.Name] = JsonNode.Parse(property.Value.GetRawText());
                }
            }
        }
    }

    private sealed class ToolCallParts
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public StringBuilder Arguments { get; } = new();
    }
}
