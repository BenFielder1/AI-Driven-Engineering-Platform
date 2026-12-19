using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-600: Gemini <c>streamGenerateContent?alt=sse</c>. Each event is a <c>GenerateContentResponse</c>:
/// <c>candidates[0].content.parts</c> (text pieces, whole <c>functionCall</c> parts with <c>name</c>, <c>args</c> and an
/// optional <c>id</c>, <c>thoughtSignature</c>s, <c>thought</c> summaries, which aren't answer text),
/// <c>candidates[0].finishReason</c> (<c>MAX_TOKENS</c> is <c>length</c>; <c>STOP</c> is <c>tool_calls</c> with calls, else
/// <c>stop</c>) and <c>usageMetadata</c> (<c>promptTokenCount</c> including <c>cachedContentTokenCount</c>;
/// <c>candidatesTokenCount</c> plus <c>thoughtsTokenCount</c> as output). The stream has no end marker: it ends with the
/// body, complete once a finish reason arrived. Every part is kept, in order, as the turn's provider items (FR-598). An
/// <c>error</c> event fails the call, transient for <c>UNAVAILABLE</c>, <c>RESOURCE_EXHAUSTED</c> and <c>INTERNAL</c>.
/// </summary>
internal sealed class GeminiStreamAccumulator(string providerName, int turn) : ILlmStreamAccumulator
{
    private readonly StringBuilder _text = new();
    private readonly List<LlmToolCall> _calls = [];
    private readonly JsonArray _parts = [];
    private bool _hasText;
    private int _inputTokens;
    private int _cachedTokens;
    private int _outputTokens;
    private string? _finishReason;

    public bool Completed => _finishReason is not null;

    public bool Ended => false;

    public bool HasOutput => _text.Length > 0 || _calls.Count > 0;

    public void Add(string data)
    {
        using var doc = LlmStream.Parse(providerName, data);
        Add(doc.RootElement);
    }

    public LlmStreamedMessage Result() =>
        new(_text.ToString(), [.. _calls], _inputTokens, _outputTokens, StopReason(), _hasText, null)
        {
            CachedInputTokens = _cachedTokens,
            ProviderItems = _parts.Count == 0 ? null : _parts.ToJsonString(),
        };

    public LlmStreamedMessage FromJson(JsonElement root)
    {
        Add(root);
        _finishReason ??= "STOP";
        return Result();
    }

    private void Add(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
        {
            var status = LlmHttp.String(error, "status");
            var detail = LlmHttp.ErrorDetail(root.GetRawText());
            throw new LlmProviderException(
                detail is null ? $"{providerName} sent a stream error ({status ?? "unknown"})." : $"{providerName} sent a stream error ({status ?? "unknown"}): {detail}",
                transient: status is null or "UNAVAILABLE" or "RESOURCE_EXHAUSTED" or "INTERNAL" or "DEADLINE_EXCEEDED");
        }

        if (root.TryGetProperty("usageMetadata", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            _inputTokens = LlmHttp.Int(usage, "promptTokenCount");
            _cachedTokens = LlmHttp.Int(usage, "cachedContentTokenCount");
            _outputTokens = LlmHttp.Int(usage, "candidatesTokenCount") + LlmHttp.Int(usage, "thoughtsTokenCount");
        }

        if (root.TryGetProperty("promptFeedback", out var feedback) && LlmHttp.String(feedback, "blockReason") is { } blocked)
        {
            _finishReason ??= blocked;
        }

        if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
        {
            return;
        }

        var candidate = candidates[0];
        if (candidate.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                _parts.Add(JsonNode.Parse(part.GetRawText()));
                var thought = part.TryGetProperty("thought", out var t) && t.ValueKind == JsonValueKind.True;
                if (!thought && LlmHttp.String(part, "text") is { } text)
                {
                    _text.Append(text);
                    _hasText = true;
                }

                if (part.TryGetProperty("functionCall", out var call) && call.ValueKind == JsonValueKind.Object)
                {
                    _calls.Add(new LlmToolCall(
                        LlmHttp.String(call, "id") ?? LlmHttp.CallId(turn, _calls.Count + 1),
                        LlmHttp.String(call, "name") ?? string.Empty,
                        call.TryGetProperty("args", out var args) ? args.GetRawText() : "{}"));
                }
            }
        }

        if (LlmHttp.String(candidate, "finishReason") is { Length: > 0 } finish and not "FINISH_REASON_UNSPECIFIED")
        {
            _finishReason = finish;
        }
    }

    private string StopReason() => _finishReason switch
    {
        "MAX_TOKENS" => "length",
        "STOP" or null => _calls.Count > 0 ? "tool_calls" : "stop",
        var other => other.ToLowerInvariant(),
    };
}
