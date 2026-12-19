using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>
/// FR-598: one hosted adapter as the contract suite drives it: how to build it, its recorded responses
/// (<c>Llm/Recorded/{Dir}/</c>: <c>text.sse</c>, <c>tool-call.sse</c>, <c>final.sse</c>, <c>models.json</c>, and its entry in
/// <c>errors.json</c>), its fixed addresses and what its wire format must show. The recordings are real-shaped responses
/// written from each provider's documented format; no test calls a real API (CLAUDE.md rule 10).
/// </summary>
public sealed record LlmProviderProfile(
    string Dir,
    LlmProvider Kind,
    string Model,
    Func<HttpClient, IOptions<LlmOptions>, IHostedLlmProvider> Create,
    string CompletionUrl,
    string KeyCheckUrl,
    string CallId,
    int LoopCacheWriteTokens,
    int RejectedStatus, // the status the provider really sends for a bad key (Gemini and xAI: 400)
    IReadOnlyList<string> ListedIds,
    Action<JsonElement> AssertForced,
    Action<JsonElement> AssertReplay)
{
    public override string ToString() => Dir;
}

/// <summary>The six hosted adapters (FR-598–FR-601).</summary>
public static class LlmProviderProfiles
{
    public const string ApiKey = "sk-contract-test-key-1234";

    public static IReadOnlyList<LlmProviderProfile> All { get; } =
    [
        new(
            "anthropic",
            LlmProvider.Anthropic,
            "claude-opus-5-5",
            (http, options) => new AnthropicLlmProvider(http, options),
            "https://api.anthropic.com/v1/messages",
            "https://api.anthropic.com/v1/models?limit=1",
            "toolu_01A",
            50,
            401,
            ["claude-sonnet-5-5", "claude-preview-6", "claude-opus-5-5"],
            body => Assert.Equal("none", body.GetProperty("tool_choice").GetProperty("type").GetString()),
            body =>
            {
                var messages = body.GetProperty("messages").EnumerateArray().ToList();
                Assert.Equal(["user", "assistant", "user"], messages.Select(m => m.GetProperty("role").GetString()));
                var blocks = messages[1].GetProperty("content").EnumerateArray().ToList();
                Assert.Equal(("text", "tool_use", "toolu_01A"), (blocks[0].GetProperty("type").GetString(), blocks[1].GetProperty("type").GetString(), blocks[1].GetProperty("id").GetString()));
                var result = messages[2].GetProperty("content")[0];
                Assert.Equal(("tool_result", "toolu_01A"), (result.GetProperty("type").GetString(), result.GetProperty("tool_use_id").GetString()));
            }),
        new(
            "openai",
            LlmProvider.Openai,
            "gpt-6.2-sol",
            (http, options) => new OpenAiLlmProvider(http, options),
            "https://api.openai.com/v1/responses",
            "https://api.openai.com/v1/models",
            "call_abc",
            0,
            401,
            ["gpt-6.2-sol", "gpt-6-astra", "gpt-6.3-astra"],
            AssertResponsesForced,
            body => AssertResponsesReplay(body, "developer")),
        new(
            "gemini",
            LlmProvider.Gemini,
            "gemini-4-carbon",
            (http, options) => new GeminiLlmProvider(http, options),
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-4-carbon:streamGenerateContent?alt=sse",
            "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1",
            "fc-1",
            0,
            400,
            ["gemini-4-carbon", "gemini-3.8-flash"],
            body => Assert.Equal("NONE", body.GetProperty("toolConfig").GetProperty("functionCallingConfig").GetProperty("mode").GetString()),
            body =>
            {
                var contents = body.GetProperty("contents").EnumerateArray().ToList();
                Assert.Equal(["user", "model", "user"], contents.Select(c => c.GetProperty("role").GetString()));
                var call = contents[1].GetProperty("parts")[0];
                Assert.Equal(("c2lnLXRvb2w=", "fc-1"), (call.GetProperty("thoughtSignature").GetString(), call.GetProperty("functionCall").GetProperty("id").GetString()));
                var response = contents[2].GetProperty("parts")[0].GetProperty("functionResponse");
                Assert.Equal(("fc-1", "list_files"), (response.GetProperty("id").GetString(), response.GetProperty("name").GetString()));
                Assert.StartsWith("README.md", response.GetProperty("response").GetProperty("result").GetString(), StringComparison.Ordinal);
            }),
        new(
            "xai",
            LlmProvider.Xai,
            "grok-4.7",
            (http, options) => new XaiLlmProvider(http, options),
            "https://api.x.ai/v1/responses",
            "https://api.x.ai/v1/models",
            "call_abc",
            0,
            400,
            ["grok-4.3", "grok-4.7"],
            AssertResponsesForced,
            body => AssertResponsesReplay(body, "system")),
        new(
            "mistral",
            LlmProvider.Mistral,
            "mistral-large-4-0",
            (http, options) => new MistralLlmProvider(http, options),
            "https://api.mistral.ai/v1/chat/completions",
            "https://api.mistral.ai/v1/models",
            "D681PevKs",
            0,
            401,
            ["mistral-large-4-0", "codestral-2"],
            body => Assert.Equal("none", body.GetProperty("tool_choice").GetString()),
            body =>
            {
                var messages = AssertChatReplay(body, "D681PevKs");
                Assert.False(messages[2].TryGetProperty("reasoning_details", out _));
            }),
        new(
            "openrouter",
            LlmProvider.Openrouter,
            "z-ai/glm-5",
            (http, options) => new OpenRouterLlmProvider(http, options),
            "https://openrouter.ai/api/v1/chat/completions",
            "https://openrouter.ai/api/v1/key",
            "call_or_1",
            50,
            401,
            ["z-ai/glm-5", "anthropic/claude-opus-5-5", "z-ai/glm-4.9-air"],
            body => Assert.Equal("none", body.GetProperty("tool_choice").GetString()),
            body =>
            {
                var messages = AssertChatReplay(body, "call_or_1");
                var reasoning = Assert.Single(messages[2].GetProperty("reasoning_details").EnumerateArray());
                Assert.Equal(("reasoning.text", "Need files.", "sig-1"), (reasoning.GetProperty("type").GetString(), reasoning.GetProperty("text").GetString(), reasoning.GetProperty("signature").GetString()));
            }),
    ];

    public static TheoryData<string> Names => [.. All.Select(p => p.Dir)];

    public static LlmProviderProfile Get(string dir) => All.Single(p => p.Dir == dir);

    public static IOptions<LlmOptions> Options(TimeSpan? requestTimeout = null) =>
        Microsoft.Extensions.Options.Options.Create(new LlmOptions { RequestTimeout = requestTimeout ?? TimeSpan.FromSeconds(30), StreamIdleTimeout = TimeSpan.FromSeconds(10) });

    public static string Recorded(string dir, string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Llm", "Recorded", dir, file));

    /// <summary>The recorded error body a provider sends with <paramref name="status"/> (401, 429, 500 or 503).</summary>
    public static string ErrorBody(string dir, int status)
    {
        using var doc = JsonDocument.Parse(Recorded(string.Empty, "errors.json"));
        return doc.RootElement.GetProperty(dir).GetProperty(status.ToString(System.Globalization.CultureInfo.InvariantCulture)).GetRawText();
    }

    private static void AssertResponsesForced(JsonElement body)
    {
        Assert.Equal("none", body.GetProperty("tool_choice").GetString());
        Assert.Equal("list_files", body.GetProperty("tools")[0].GetProperty("name").GetString());
    }

    private static void AssertResponsesReplay(JsonElement body, string systemRole)
    {
        var input = body.GetProperty("input").EnumerateArray().ToList();
        Assert.Equal(systemRole, input[0].GetProperty("role").GetString());
        Assert.Equal("user", input[1].GetProperty("role").GetString());

        // FR-598: the turn's reasoning item goes back unchanged, before its call.
        Assert.Equal(("reasoning", "rs_2", "gAAAAB-tool-reasoning"), (input[2].GetProperty("type").GetString(), input[2].GetProperty("id").GetString(), input[2].GetProperty("encrypted_content").GetString()));
        Assert.Equal(("function_call", "call_abc", "list_files"), (input[3].GetProperty("type").GetString(), input[3].GetProperty("call_id").GetString(), input[3].GetProperty("name").GetString()));
        Assert.Equal(("function_call_output", "call_abc"), (input[4].GetProperty("type").GetString(), input[4].GetProperty("call_id").GetString()));
        Assert.StartsWith("README.md", input[4].GetProperty("output").GetString(), StringComparison.Ordinal);
        Assert.Equal(5, input.Count);
    }

    private static List<JsonElement> AssertChatReplay(JsonElement body, string callId)
    {
        var messages = body.GetProperty("messages").EnumerateArray().ToList();
        Assert.Equal(["system", "user", "assistant", "tool"], messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal("Listing.", messages[2].GetProperty("content").GetString());
        Assert.Equal(callId, messages[2].GetProperty("tool_calls")[0].GetProperty("id").GetString());
        Assert.Equal(callId, messages[3].GetProperty("tool_call_id").GetString());
        return messages;
    }
}

/// <summary>A request a <see cref="RecordedHandler"/> received.</summary>
public sealed record RecordedRequest(HttpMethod Method, string Uri, IReadOnlyDictionary<string, string> Headers, string Body)
{
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;
}

/// <summary>
/// Answers queued recorded responses in order (SSE bodies as <c>text/event-stream</c>, others as JSON) and records every
/// request. With <see cref="Stall"/>, answers headers and then sends nothing until the request is cancelled.
/// </summary>
public sealed class RecordedHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<(HttpStatusCode Status, string Body)> _responses = new();
    private readonly ConcurrentQueue<RecordedRequest> _requests = new();

    public IReadOnlyList<RecordedRequest> Requests => [.. _requests];

    public bool Stall { get; init; }

    public RecordedHandler Then(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _responses.Enqueue((status, body));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        _requests.Enqueue(new RecordedRequest(request.Method, request.RequestUri!.ToString(), headers, body));
        if (Stall)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingStream()) };
        }

        var (status, text) = _responses.TryDequeue(out var next) ? next : throw new InvalidOperationException("No recorded response is queued.");
        var mediaType = text.StartsWith("data:", StringComparison.Ordinal) || text.StartsWith("event:", StringComparison.Ordinal) || text.StartsWith(':')
            ? "text/event-stream"
            : "application/json";
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, mediaType) };
    }

    /// <summary>A body that never sends a byte; a read waits until its token is cancelled.</summary>
    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>A tool executor with one tool, <c>list_files</c>, that always answers with two file names.</summary>
public sealed class ListFilesTool : ILlmToolExecutor
{
    public IReadOnlyList<LlmToolDefinition> Definitions { get; } =
    [
        new("list_files", "List the files under a path.", JsonDocument.Parse("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}""").RootElement.Clone()),
    ];

    public bool LimitReached => false;

    public List<LlmToolCall> Calls { get; } = [];

    public Task<LlmToolResult> ExecuteAsync(LlmToolCall toolCall, CancellationToken cancellationToken)
    {
        Calls.Add(toolCall);
        return Task.FromResult(new LlmToolResult(toolCall.Id, "README.md\nsrc/", false));
    }

    public Task<string?> FallbackContextAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
}
