using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// Ollama chat API (FR-22): <c>POST {BaseUrl}/api/chat</c>, streamed (FR-161, <c>stream: true</c>, NDJSON,
/// <see cref="OllamaStreamAccumulator"/>); no key. The output cap is <c>options.num_predict</c>; token counts come from
/// <c>prompt_eval_count</c> / <c>eval_count</c> of the last (<c>done</c>) line.
/// </summary>
public sealed class OllamaLlmProvider(HttpClient http, IOptions<LlmOptions> options) : ILlmProvider, IToolCallingLlmProvider
{
    private const string Name = "Ollama";

    public LlmProvider Kind => LlmProvider.Ollama;

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var messages = new List<object> { new { role = "system", content = request.System } };
        messages.AddRange(request.Messages.Select(m => new { role = m.Role == LlmRole.Assistant ? "assistant" : "user", content = m.Content }));
        var body = new
        {
            model = request.Model,
            messages,
            stream = true,
            options = new { numPredict = request.MaxTokens ?? options.Value.MaxOutputTokens },
        };

        var reply = await SendAsync(body, turn: 1, cancellationToken);
        if (!reply.HasText)
        {
            throw LlmHttp.Unreadable(Name, "no message content");
        }

        return new LlmCompletion(reply.Text, reply.InputTokens, reply.OutputTokens, reply.StopReason);
    }

    /// <summary>
    /// FR-71: <c>POST {BaseUrl}/api/show</c> for the model; it takes tools when its <c>capabilities</c> list
    /// <c>tools</c>. An older Ollama without <c>capabilities</c>, or any failure, counts as no tool support (the run then
    /// falls back to a context-only prompt and records <c>tools_unsupported</c>).
    /// </summary>
    public async Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            using var doc = await LlmHttp.PostAsync(
                http,
                Name,
                LlmHttp.Combine(options.Value.ResolveOllamaBaseUrl().ToString(), "api/show"),
                new { model = request.Model },
                null,
                options.Value.StreamIdleTimeout,
                cancellationToken);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("capabilities", out var capabilities)
                && capabilities.ValueKind == JsonValueKind.Array
                && capabilities.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "tools");
        }
        catch (LlmProviderException)
        {
            return false;
        }
    }

    /// <summary>
    /// FR-71: one <c>/api/chat</c> turn with <c>tools</c> (function definitions, as OpenAI). Each earlier exchange is an
    /// <c>assistant</c> message with <c>tool_calls</c> (<c>function.name</c>, <c>function.arguments</c> as an object) followed by
    /// one <c>tool</c> message per result (<c>tool_name</c>, <c>content</c>). A forced final answer omits the tools. Ollama
    /// may give no call ids, so missing ones are generated.
    /// </summary>
    public async Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        var request = toolRequest.Request;
        var messages = new List<object> { new { role = "system", content = request.System } };
        messages.AddRange(request.Messages.Select(m => new { role = m.Role == LlmRole.Assistant ? "assistant" : "user", content = m.Content }));
        foreach (var exchange in toolRequest.SentExchanges)
        {
            messages.Add(new
            {
                role = "assistant",
                content = exchange.AssistantText,
                toolCalls = exchange.Calls.Select(c => new { function = new { name = c.Name, arguments = LlmHttp.ObjectOrEmpty(c.ArgumentsJson) } }).ToArray(),
            });
            messages.AddRange(exchange.Results.Select(r => new
            {
                role = "tool",
                content = r.Content,
                toolName = exchange.Calls.FirstOrDefault(c => c.Id == r.CallId)?.Name ?? string.Empty,
            }));
        }

        messages.AddRange(toolRequest.TrailingMessages.Select(m => new { role = m.Role == LlmRole.Assistant ? "assistant" : "user", content = m.Content }));

        var body = new
        {
            model = request.Model,
            messages,
            stream = true,
            tools = toolRequest.ForceFinalAnswer
                ? null
                : toolRequest.Tools.Select(t => new { type = "function", function = new { name = t.Name, description = t.Description, parameters = t.InputSchema } }).ToArray(),
            options = new { numPredict = request.MaxTokens ?? options.Value.MaxOutputTokens },
        };

        var reply = await SendAsync(body, toolRequest.Exchanges.Count + 1, cancellationToken);
        return new LlmToolTurn(reply.Text, reply.Calls, reply.InputTokens, reply.OutputTokens, reply.StopReason);
    }

    private Task<LlmStreamedMessage> SendAsync(object body, int turn, CancellationToken cancellationToken) =>
        LlmStream.SendAsync(
            http,
            options.Value,
            Name,
            LlmHttp.Combine(options.Value.ResolveOllamaBaseUrl().ToString(), "api/chat"),
            body,
            null,
            LlmStreamFormat.Ndjson,
            new OllamaStreamAccumulator(Name, turn),
            cancellationToken);
}

/// <summary>
/// Ollama <c>/api/chat</c> streaming (FR-161): one JSON object per line with <c>message.content</c> pieces and whole
/// <c>message.tool_calls</c> (arguments as objects), then a last line with <c>done: true</c>, <c>done_reason</c>,
/// <c>prompt_eval_count</c> and <c>eval_count</c>. A line with <c>error</c> fails the call (transient). A non-streamed reply
/// is that last line with the whole message, so the same reading applies.
/// </summary>
internal sealed class OllamaStreamAccumulator(string providerName, int turn) : ILlmStreamAccumulator
{
    private readonly StringBuilder _text = new();
    private readonly List<LlmToolCall> _calls = [];
    private bool _hasText;
    private int _inputTokens;
    private int _outputTokens;
    private string? _doneReason;

    public bool Completed { get; private set; }

    public bool Ended => Completed;

    public bool HasOutput => _text.Length > 0 || _calls.Count > 0;

    public void Add(string data)
    {
        using var doc = LlmStream.Parse(providerName, data);
        Add(doc.RootElement, streamed: true);
    }

    public LlmStreamedMessage Result() =>
        new(_text.ToString(), [.. _calls], _inputTokens, _outputTokens, _doneReason ?? "stop", _hasText, null);

    public LlmStreamedMessage FromJson(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
        {
            throw LlmHttp.Unreadable(providerName, "no message");
        }

        Add(root, streamed: false);
        return Result();
    }

    private void Add(JsonElement root, bool streamed)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (streamed && root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
        {
            var detail = LlmHttp.ErrorDetail(root.GetRawText());
            throw new LlmProviderException(detail is null ? $"{providerName} sent a stream error." : $"{providerName} sent a stream error: {detail}", transient: true);
        }

        if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
        {
            if (LlmHttp.String(message, "content") is { } content)
            {
                _hasText = true;
                _text.Append(content);
            }

            if (message.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
            {
                foreach (var call in toolCalls.EnumerateArray())
                {
                    var function = call.TryGetProperty("function", out var f) ? f : default;
                    var arguments = function.ValueKind == JsonValueKind.Object && function.TryGetProperty("arguments", out var a)
                        ? (a.ValueKind == JsonValueKind.String ? LlmStream.ToolArguments(a.GetString() ?? string.Empty) : a.GetRawText())
                        : "{}";
                    _calls.Add(new LlmToolCall(
                        LlmHttp.String(call, "id") ?? LlmHttp.CallId(turn, _calls.Count + 1),
                        LlmHttp.String(function, "name") ?? string.Empty,
                        arguments));
                }
            }
        }

        if (!streamed || (root.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.True))
        {
            Completed = true;
            _doneReason = LlmHttp.String(root, "done_reason");
            _inputTokens = LlmHttp.Int(root, "prompt_eval_count");
            _outputTokens = LlmHttp.Int(root, "eval_count");
        }
    }
}
