using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// One provider reply assembled from a stream (FR-161), or from a whole JSON body: the text, the tool calls (arguments as
/// JSON text), the reported token usage, the stop reason, and whether the provider sent any text at all (OpenAI can answer
/// with no content and a <see cref="Refusal"/>).
/// </summary>
internal sealed record LlmStreamedMessage(
    string Text,
    IReadOnlyList<LlmToolCall> Calls,
    int InputTokens,
    int OutputTokens,
    string StopReason,
    bool HasText,
    string? Refusal)
{
    /// <summary>FR-598: the input tokens read from the prompt cache (part of <see cref="InputTokens"/>).</summary>
    public int CachedInputTokens { get; init; }

    /// <summary>FR-598: the input tokens written to the prompt cache (part of <see cref="InputTokens"/>).</summary>
    public int CacheWriteTokens { get; init; }

    /// <summary>FR-598: what the provider needs back unchanged on the next turn (<see cref="LlmToolTurn.ProviderItems"/>).</summary>
    public string? ProviderItems { get; init; }

    /// <summary>FR-605: what the provider says the request cost in USD (OpenRouter's <c>usage.cost</c>), else <c>null</c>.</summary>
    public decimal? ProviderCost { get; init; }

    public LlmCompletion ToCompletion() =>
        new(Text, InputTokens, OutputTokens, StopReason) { CachedInputTokens = CachedInputTokens, CacheWriteTokens = CacheWriteTokens, ProviderCost = ProviderCost };

    public LlmToolTurn ToTurn() =>
        new(Text, Calls, InputTokens, OutputTokens, StopReason)
        {
            CachedInputTokens = CachedInputTokens,
            CacheWriteTokens = CacheWriteTokens,
            ProviderItems = ProviderItems,
            ProviderCost = ProviderCost,
        };
}

/// <summary>How a provider frames its stream: Server-Sent Events (all hosted providers) or newline-delimited JSON (Ollama).</summary>
internal enum LlmStreamFormat
{
    Sse = 0,
    Ndjson = 1,
}

/// <summary>
/// Assembles one provider's streamed reply (FR-161). <see cref="Add"/> gets each SSE event's <c>data</c> or each NDJSON
/// line; it throws <see cref="LlmProviderException"/> for an error event. Reading stops at <see cref="Ended"/> (or the end of
/// the body); the reply counts only when <see cref="Completed"/> (its final stop event arrived).
/// </summary>
internal interface ILlmStreamAccumulator
{
    /// <summary>The final stop event arrived (Anthropic <c>message_stop</c>, OpenAI a <c>finish_reason</c> followed by the usage
    /// chunk or <c>[DONE]</c>, Ollama <c>done</c>).</summary>
    bool Completed { get; }

    /// <summary>Nothing more will come (Anthropic <c>message_stop</c>, OpenAI <c>[DONE]</c>, Ollama <c>done</c>).</summary>
    bool Ended { get; }

    /// <summary>FR-297: some output (text, a refusal or a tool call) has arrived.</summary>
    bool HasOutput { get; }

    void Add(string data);

    LlmStreamedMessage Result();

    /// <summary>The same reply from a whole (non-streamed) JSON body, for a server that ignored <c>stream</c>.</summary>
    LlmStreamedMessage FromJson(JsonElement root);
}

/// <summary>
/// FR-161: one streamed provider call. The request is sent with <see cref="HttpCompletionOption.ResponseHeadersRead"/> and
/// the body read as it arrives, under two timeouts that both surface as the usual transient <see cref="LlmProviderException"/>
/// (retried by the job worker, FR-25): <c>Llm:RequestTimeout</c> for the whole call, and <c>Llm:StreamIdleTimeout</c> for
/// any wait with no bytes (for the headers, and between reads). A stream that ends before its final stop event is also a
/// transient failure. The caller's token (run cancelled, lease lost) aborts the call and surfaces as cancellation.
/// HTTP error statuses are classified as for non-streamed calls. A server that answers <c>application/json</c> instead
/// of a stream (e.g. an OpenAI-compatible proxy that ignores <c>stream</c>) is read as a whole body.
/// </summary>
internal static class LlmStream
{
    public static async Task<LlmStreamedMessage> SendAsync(
        HttpClient http,
        LlmOptions options,
        string providerName,
        Uri url,
        object body,
        Action<HttpRequestMessage>? configure,
        LlmStreamFormat format,
        ILlmStreamAccumulator accumulator,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: LlmHttp.Json) };
        configure?.Invoke(request);

        using var call = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        call.CancelAfter(options.RequestTimeout);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(call.Token);
        try
        {
            idle.CancelAfter(options.StreamIdleTimeout);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, idle.Token);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);

            await using var raw = await response.Content.ReadAsStreamAsync(call.Token);
            await using var stream = new IdleTimeoutStream(raw, idle, options.StreamIdleTimeout);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                throw LlmHttp.StatusFailure(providerName, status, await reader.ReadToEndAsync(call.Token));
            }

            if (response.Content.Headers.ContentType?.MediaType is "application/json")
            {
                var text = await reader.ReadToEndAsync(call.Token);
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    return accumulator.FromJson(doc.RootElement);
                }
                catch (JsonException ex)
                {
                    throw new LlmProviderException($"{providerName} returned a response that isn't JSON.", transient: false, status, innerException: ex);
                }
            }

            if (format == LlmStreamFormat.Sse)
            {
                await ReadSseAsync(reader, accumulator, call.Token);
            }
            else
            {
                await ReadNdjsonAsync(reader, accumulator, call.Token);
            }

            return accumulator.Completed
                ? accumulator.Result()
                : throw new LlmProviderException($"{providerName}'s stream ended before the reply was complete.", transient: true);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw TimedOut(providerName, options, call.IsCancellationRequested, ex);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException && cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("The LLM call was cancelled.", ex, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException && idle.IsCancellationRequested)
        {
            // An aborted read can surface as an I/O error rather than a cancellation.
            throw TimedOut(providerName, options, call.IsCancellationRequested, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmProviderException($"{providerName} could not be reached ({ex.HttpRequestError}).", transient: true, innerException: ex);
        }
        catch (IOException ex)
        {
            throw new LlmProviderException($"{providerName}'s stream was interrupted.", transient: true, innerException: ex);
        }
    }

    /// <summary>
    /// Server-Sent Events: <c>data:</c> lines (joined with newlines) make one event, dispatched at a blank line or the end of
    /// the body; <c>event:</c>, <c>id:</c>, <c>retry:</c> and comment (<c>:</c>) lines are ignored (the payloads carry their type).
    /// </summary>
    private static async Task ReadSseAsync(StreamReader reader, ILlmStreamAccumulator accumulator, CancellationToken cancellationToken)
    {
        var data = new StringBuilder();
        var hasData = false;
        while (!accumulator.Ended && await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0)
            {
                if (hasData)
                {
                    Add(accumulator, data.ToString());
                    data.Clear();
                    hasData = false;
                }

                continue;
            }

            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                var value = line.AsSpan(5);
                if (value.StartsWith(" "))
                {
                    value = value[1..];
                }

                if (hasData)
                {
                    data.Append('\n');
                }

                data.Append(value);
                hasData = true;
            }
        }

        if (hasData && !accumulator.Ended)
        {
            Add(accumulator, data.ToString());
        }
    }

    /// <summary>Adds one event and marks the first streamed output (FR-297, <see cref="LlmFirstTokenProbe"/>).</summary>
    private static void Add(ILlmStreamAccumulator accumulator, string data)
    {
        accumulator.Add(data);
        if (accumulator.HasOutput)
        {
            LlmFirstTokenProbe.MarkFirstToken();
        }
    }

    /// <summary>Newline-delimited JSON: one object per non-blank line.</summary>
    private static async Task ReadNdjsonAsync(StreamReader reader, ILlmStreamAccumulator accumulator, CancellationToken cancellationToken)
    {
        while (!accumulator.Ended && await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                Add(accumulator, line);
            }
        }
    }

    private static LlmProviderException TimedOut(string providerName, LlmOptions options, bool wholeCall, Exception inner) =>
        wholeCall
            ? new LlmProviderException($"{providerName} did not finish within the request timeout ({options.RequestTimeout}).", transient: true, innerException: inner)
            : new LlmProviderException($"{providerName} sent no data for {options.StreamIdleTimeout} (stream idle timeout).", transient: true, innerException: inner);

    /// <summary>Parses one stream chunk; a chunk that isn't JSON is a transient failure (a garbled stream).</summary>
    internal static JsonDocument Parse(string providerName, string data)
    {
        try
        {
            return JsonDocument.Parse(data);
        }
        catch (JsonException ex)
        {
            throw new LlmProviderException($"{providerName} sent a stream event that isn't JSON.", transient: true, innerException: ex);
        }
    }

    /// <summary>
    /// A tool call's accumulated argument text: <c>{}</c> when empty, the JSON value as parsed when it is valid JSON, else the
    /// text as sent (e.g. cut off by the output limit), which the tool then reports as invalid arguments.
    /// </summary>
    internal static string ToolArguments(string accumulated)
    {
        if (string.IsNullOrWhiteSpace(accumulated))
        {
            return "{}";
        }

        try
        {
            using var doc = JsonDocument.Parse(accumulated);
            return doc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            return accumulated;
        }
    }
}

/// <summary>
/// A read-only stream that fails a read with no bytes for <c>timeout</c>: every read restarts <paramref name="idle"/>'s
/// timer and reads with its token (which is linked to the call's token, so the caller's token is honoured through it).
/// </summary>
internal sealed class IdleTimeoutStream(Stream inner, CancellationTokenSource idle, TimeSpan timeout) : Stream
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
        cancellationToken.ThrowIfCancellationRequested();
        idle.CancelAfter(timeout);
        try
        {
            return await inner.ReadAsync(buffer, idle.Token);
        }
        finally
        {
            if (!idle.IsCancellationRequested)
            {
                idle.CancelAfter(Timeout.InfiniteTimeSpan);
            }
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync();
        await base.DisposeAsync();
    }
}
