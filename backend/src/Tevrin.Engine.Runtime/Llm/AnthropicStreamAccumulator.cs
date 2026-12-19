using System.Text;
using System.Text.Json;

namespace Tevrin.Engine.Runtime.Llm;

internal sealed class AnthropicStreamAccumulator(string providerName, int turn) : ILlmStreamAccumulator
{
    private readonly SortedDictionary<int, Block> _blocks = [];
    private int _inputTokens;
    private int _cacheRead;
    private int _cacheWrite;
    private int _outputTokens;
    private string? _stopReason;

    public bool Completed { get; private set; }

    public bool Ended => Completed;

    public bool HasOutput => _blocks.Values.Any(b => b.Content.Length > 0 || b.Type == "tool_use");

    public void Add(string data)
    {
        using var doc = LlmStream.Parse(providerName, data);
        var root = doc.RootElement;
        switch (LlmHttp.String(root, "type"))
        {
            case "message_start" when root.TryGetProperty("message", out var message):
                _inputTokens = LlmHttp.Int(message, "usage", "input_tokens");
                _cacheRead = LlmHttp.Int(message, "usage", "cache_read_input_tokens");
                _cacheWrite = LlmHttp.Int(message, "usage", "cache_creation_input_tokens");
                _outputTokens = LlmHttp.Int(message, "usage", "output_tokens");
                break;
            case "content_block_start" when root.TryGetProperty("content_block", out var start):
                var block = new Block(LlmHttp.String(start, "type") ?? string.Empty, LlmHttp.String(start, "id"), LlmHttp.String(start, "name"));
                if (block.Type == "text" && LlmHttp.String(start, "text") is { Length: > 0 } initial)
                {
                    block.Content.Append(initial);
                }

                _blocks[LlmHttp.Int(root, "index")] = block;
                break;
            case "content_block_delta" when root.TryGetProperty("delta", out var delta):
                var index = LlmHttp.Int(root, "index");
                if (!_blocks.TryGetValue(index, out var target))
                {
                    target = new Block("text", null, null);
                    _blocks[index] = target;
                }

                switch (LlmHttp.String(delta, "type"))
                {
                    case "text_delta" when LlmHttp.String(delta, "text") is { } text:
                        target.Content.Append(text);
                        break;
                    case "input_json_delta" when LlmHttp.String(delta, "partial_json") is { } json:
                        target.Content.Append(json);
                        break;
                }

                break;
            case "message_delta":
                if (root.TryGetProperty("delta", out var messageDelta) && LlmHttp.String(messageDelta, "stop_reason") is { } stop)
                {
                    _stopReason = stop;
                }

                if (root.TryGetProperty("usage", out var usage))
                {
                    // Cumulative counts; input_tokens may also be repeated here.
                    _outputTokens = LlmHttp.Int(usage, "output_tokens") is > 0 and var output ? output : _outputTokens;
                    _inputTokens = LlmHttp.Int(usage, "input_tokens") is > 0 and var input ? input : _inputTokens;
                    _cacheRead = LlmHttp.Int(usage, "cache_read_input_tokens") is > 0 and var read ? read : _cacheRead;
                    _cacheWrite = LlmHttp.Int(usage, "cache_creation_input_tokens") is > 0 and var written ? written : _cacheWrite;
                }

                break;
            case "message_stop":
                Completed = true;
                break;
            case "error":
                throw StreamError(root);
        }
    }

    public LlmStreamedMessage Result()
    {
        var text = new StringBuilder();
        var calls = new List<LlmToolCall>();
        foreach (var block in _blocks.Values)
        {
            switch (block.Type)
            {
                case "text":
                    text.Append(block.Content);
                    break;
                case "tool_use":
                    calls.Add(new LlmToolCall(
                        block.Id ?? LlmHttp.CallId(turn, calls.Count + 1),
                        block.Name ?? string.Empty,
                        LlmStream.ToolArguments(block.Content.ToString())));
                    break;
            }
        }

        return new LlmStreamedMessage(text.ToString(), calls, _inputTokens + _cacheRead + _cacheWrite, _outputTokens, _stopReason ?? "unknown", true, null)
        {
            CachedInputTokens = _cacheRead,
            CacheWriteTokens = _cacheWrite,
        };
    }

    public LlmStreamedMessage FromJson(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
        {
            throw LlmHttp.Unreadable(providerName, "no content");
        }

        var text = new StringBuilder();
        var calls = new List<LlmToolCall>();
        foreach (var block in content.EnumerateArray())
        {
            switch (LlmHttp.String(block, "type"))
            {
                case "text" when LlmHttp.String(block, "text") is { } part:
                    text.Append(part);
                    break;
                case "tool_use":
                    calls.Add(new LlmToolCall(
                        LlmHttp.String(block, "id") ?? LlmHttp.CallId(turn, calls.Count + 1),
                        LlmHttp.String(block, "name") ?? string.Empty,
                        block.TryGetProperty("input", out var input) ? input.GetRawText() : "{}"));
                    break;
            }
        }

        var read = LlmHttp.Int(root, "usage", "cache_read_input_tokens");
        var written = LlmHttp.Int(root, "usage", "cache_creation_input_tokens");
        return new LlmStreamedMessage(
            text.ToString(),
            calls,
            LlmHttp.Int(root, "usage", "input_tokens") + read + written,
            LlmHttp.Int(root, "usage", "output_tokens"),
            LlmHttp.String(root, "stop_reason") ?? "unknown",
            true,
            null)
        {
            CachedInputTokens = read,
            CacheWriteTokens = written,
        };
    }

    /// <summary>
    /// An <c>error</c> event (<c>{"type":"error","error":{"type":"overloaded_error","message":…}}</c>): request errors
    /// (invalid request, auth, permission, not found, too large) are permanent; overload, rate limit, API and timeout
    /// errors are transient, as their HTTP statuses would be.
    /// </summary>
    private LlmProviderException StreamError(JsonElement root)
    {
        var type = root.TryGetProperty("error", out var error) ? LlmHttp.String(error, "type") : null;
        var permanent = type is "invalid_request_error" or "authentication_error" or "permission_error" or "not_found_error" or "request_too_large";
        var detail = LlmHttp.ErrorDetail(root.GetRawText());
        return new LlmProviderException(
            detail is null ? $"{providerName} sent a stream error ({type ?? "unknown"})." : $"{providerName} sent a stream error ({type ?? "unknown"}): {detail}",
            transient: !permanent);
    }

    private sealed class Block(string type, string? id, string? name)
    {
        public string Type { get; } = type;

        public string? Id { get; } = id;

        public string? Name { get; } = name;

        public StringBuilder Content { get; } = new();
    }
}
