using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-598, FR-599, FR-601: Responses API streaming (OpenAI, xAI). Typed SSE events: <c>response.output_text.delta</c>,
/// <c>response.refusal.delta</c> and <c>response.function_call_arguments.delta</c> mark streamed output; the final
/// <c>response.completed</c> (or <c>response.incomplete</c>) carries the whole <c>response</c>, which is the reply: its
/// <c>output</c> items (<c>message</c> text and refusals, <c>function_call</c> calls, <c>reasoning</c> items kept as provider
/// items), <c>usage</c> (<c>input_tokens</c>, <c>input_tokens_details.cached_tokens</c>, <c>output_tokens</c>) and the stop
/// reason (<c>length</c> for <c>incomplete_details.reason: max_output_tokens</c>, <c>tool_calls</c> with calls, else
/// <c>stop</c>). <c>response.failed</c> and <c>error</c> events fail the call: transient for server and rate-limit errors,
/// permanent otherwise.
/// </summary>
internal sealed class ResponsesStreamAccumulator(string providerName, int turn) : ILlmStreamAccumulator
{
    private readonly StringBuilder _streamed = new();
    private LlmStreamedMessage? _result;
    private bool _output;

    public bool Completed => _result is not null;

    public bool Ended => _result is not null;

    public bool HasOutput => _output;

    public void Add(string data)
    {
        if (data.Trim() == "[DONE]")
        {
            return;
        }

        using var doc = LlmStream.Parse(providerName, data);
        var root = doc.RootElement;
        switch (LlmHttp.String(root, "type"))
        {
            case "response.output_text.delta" or "response.refusal.delta" when LlmHttp.String(root, "delta") is { } delta:
                _streamed.Append(delta);
                _output = true;
                break;
            case "response.function_call_arguments.delta":
                _output = true;
                break;
            case "response.output_item.added" when root.TryGetProperty("item", out var item) && LlmHttp.String(item, "type") == "function_call":
                _output = true;
                break;
            case "response.completed" or "response.incomplete" when root.TryGetProperty("response", out var response):
                _result = Read(response);
                break;
            case "response.failed":
                var error = root.TryGetProperty("response", out var failed) && failed.TryGetProperty("error", out var e) ? e : default;
                throw Failure(error.ValueKind == JsonValueKind.Object ? error : root);
            case "error":
                throw Failure(root.TryGetProperty("error", out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : root);
        }
    }

    public LlmStreamedMessage Result() => _result ?? throw LlmHttp.Unreadable(providerName, "no final response");

    public LlmStreamedMessage FromJson(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("output", out _))
        {
            throw root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                ? Failure(error)
                : LlmHttp.Unreadable(providerName, "no output");
        }

        return Read(root);
    }

    private LlmStreamedMessage Read(JsonElement response)
    {
        var text = new StringBuilder();
        var refusal = new StringBuilder();
        var calls = new List<LlmToolCall>();
        var reasoning = new JsonArray();
        var hasText = false;
        if (response.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in output.EnumerateArray())
            {
                switch (LlmHttp.String(item, "type"))
                {
                    case "message" when item.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array:
                        foreach (var part in content.EnumerateArray())
                        {
                            if (LlmHttp.String(part, "type") == "output_text" && LlmHttp.String(part, "text") is { } piece)
                            {
                                text.Append(piece);
                                hasText = true;
                            }
                            else if (LlmHttp.String(part, "type") == "refusal" && LlmHttp.String(part, "refusal") is { } refused)
                            {
                                refusal.Append(refused);
                            }
                        }

                        break;
                    case "function_call":
                        calls.Add(new LlmToolCall(
                            LlmHttp.String(item, "call_id") ?? LlmHttp.CallId(turn, calls.Count + 1),
                            LlmHttp.String(item, "name") ?? string.Empty,
                            LlmStream.ToolArguments(LlmHttp.String(item, "arguments") ?? string.Empty)));
                        break;
                    case "reasoning":
                        reasoning.Add(JsonNode.Parse(item.GetRawText()));
                        break;
                }
            }
        }

        if (!hasText && calls.Count == 0 && refusal.Length == 0 && _streamed.Length > 0)
        {
            // A final response without its output items (a proxy that drops them): the streamed text is the answer.
            text.Append(_streamed);
            hasText = true;
        }

        var incomplete = LlmHttp.String(response, "status") == "incomplete";
        var reason = response.TryGetProperty("incomplete_details", out var details) ? LlmHttp.String(details, "reason") : null;
        var stop = incomplete && reason == "max_output_tokens" ? "length"
            : incomplete ? reason ?? "incomplete"
            : calls.Count > 0 ? "tool_calls"
            : "stop";
        return new LlmStreamedMessage(
            text.ToString(),
            calls,
            LlmHttp.Int(response, "usage", "input_tokens"),
            LlmHttp.Int(response, "usage", "output_tokens"),
            stop,
            hasText,
            refusal.Length == 0 ? null : refusal.ToString())
        {
            CachedInputTokens = LlmHttp.Int(response, "usage", "input_tokens_details", "cached_tokens"),
            ProviderItems = reasoning.Count == 0 ? null : reasoning.ToJsonString(),
        };
    }

    /// <summary>An error object (<c>code</c>, <c>message</c>): server errors and rate limits are transient (as their HTTP
    /// statuses would be), anything else permanent.</summary>
    private LlmProviderException Failure(JsonElement error)
    {
        var code = LlmHttp.String(error, "code") ?? LlmHttp.String(error, "type");
        var transient = code is null or "server_error" or "rate_limit_exceeded" or "internal_error" or "overloaded";
        var message = LlmHttp.String(error, "message");
        var detail = message is null ? null : LlmHttp.ErrorDetail(JsonSerializer.Serialize(new { error = new { message } }));
        return new LlmProviderException(
            detail is null ? $"{providerName} sent a stream error ({code ?? "unknown"})." : $"{providerName} sent a stream error ({code ?? "unknown"}): {detail}",
            transient);
    }
}
