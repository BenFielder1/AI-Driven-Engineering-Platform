using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// Shared HTTP plumbing for the real providers (FR-22, FR-25, FR-598): JSON in and out, and one failure classification —
/// timeouts and connection errors are transient, HTTP statuses follow <see cref="AgentRunRules.IsTransientStatus"/>,
/// and an unreadable success body is permanent (retrying would only spend more tokens). The worker does the retrying.
/// Error text never carries credentials (NFR-SEC): 401/403 get a fixed message and other provider messages are redacted.
/// </summary>
internal static class LlmHttp
{
    public const int MaxErrorDetailLength = 300;

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static Uri Combine(string baseUrl, string relative) =>
        new(new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/"), relative);

    /// <summary>FR-601: the provider's fixed address, unless an operator overrides it (<c>Llm:Providers:&lt;P&gt;:BaseUrl</c>,
    /// for tests or a proxy; never a user setting).</summary>
    public static string BaseUrl(LlmOptions options, LlmProvider provider, string fixedUrl) =>
        options.Providers.For(provider).BaseUrl is { Length: > 0 } configured ? configured : fixedUrl;

    /// <summary>Sets <c>Authorization: Bearer {key}</c>.</summary>
    public static void Bearer(HttpRequestMessage request, string apiKey) =>
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);

    /// <summary>FR-600, FR-601: Gemini answers a bad key with 400 and the reason <c>API_KEY_INVALID</c>, xAI with 400 and
    /// "Incorrect API key provided"; both count as 401, a rejected key. Other statuses are unchanged.</summary>
    public static int EffectiveStatus(int status, string? body) =>
        status == 400 && body is not null
            && (body.Contains("API_KEY_INVALID", StringComparison.Ordinal) || body.Contains("Incorrect API key provided", StringComparison.OrdinalIgnoreCase))
            ? 401
            : status;

    /// <summary>
    /// A non-streamed JSON <c>POST</c> (e.g. Ollama <c>/api/show</c>) that must answer within <paramref name="timeout"/> (the
    /// LLM HttpClients have no client timeout, FR-161). Completions stream instead (<see cref="LlmStream"/>).
    /// </summary>
    public static async Task<JsonDocument> PostAsync(
        HttpClient http,
        string providerName,
        Uri url,
        object body,
        Action<HttpRequestMessage>? configure,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: Json) };
        configure?.Invoke(request);
        return await SendForJsonAsync(http, providerName, request, timeout, cancellationToken);
    }

    /// <summary>FR-603: a JSON <c>GET</c> (a models list) that must answer within <paramref name="timeout"/>; failures as
    /// <see cref="PostAsync"/>.</summary>
    public static async Task<JsonDocument> GetAsync(
        HttpClient http,
        string providerName,
        Uri url,
        Action<HttpRequestMessage> configure,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        configure(request);
        return await SendForJsonAsync(http, providerName, request, timeout, cancellationToken);
    }

    private static async Task<JsonDocument> SendForJsonAsync(
        HttpClient http, string providerName, HttpRequestMessage request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        string text;
        int status;
        bool success;
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutSource.Token);
            status = (int)response.StatusCode;
            success = response.IsSuccessStatusCode;
            text = await response.Content.ReadAsStringAsync(timeoutSource.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmProviderException($"{providerName} did not answer within the request timeout.", transient: true, innerException: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmProviderException($"{providerName} could not be reached ({ex.HttpRequestError}).", transient: true, innerException: ex);
        }

        if (!success)
        {
            throw StatusFailure(providerName, status, text);
        }

        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new LlmProviderException($"{providerName} returned a response that isn't JSON.", transient: false, status, innerException: ex);
        }
    }

    /// <summary>
    /// FR-78: a minimal authenticated <c>GET</c> (list models): 2xx is valid, 401/403 rejected, anything else (network,
    /// timeout, 429, 5xx, other statuses) unavailable. The response body is never read or relayed.
    /// </summary>
    public static async Task<LlmKeyCheck> CheckKeyAsync(
        HttpClient http,
        string providerName,
        Uri url,
        Action<HttpRequestMessage> configure,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        configure(request);

        // A short per-check timeout (Llm:KeyCheckTimeout), not the client's completion timeout: a user is waiting.
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
            var status = (int)response.StatusCode;
            if (status == 400)
            {
                // Read only to classify (EffectiveStatus); never relayed.
                status = EffectiveStatus(status, await response.Content.ReadAsStringAsync(timeoutSource.Token));
            }

            return status switch
            {
                >= 200 and < 300 => new LlmKeyCheck(LlmKeyCheckOutcome.Valid, status, $"{providerName} accepted the key."),
                401 or 403 => new LlmKeyCheck(LlmKeyCheckOutcome.Rejected, status, $"{providerName} rejected the API key (HTTP {status})."),
                _ => new LlmKeyCheck(LlmKeyCheckOutcome.Unavailable, status, $"{providerName} returned HTTP {status} while checking the key."),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new LlmKeyCheck(LlmKeyCheckOutcome.Unavailable, null, $"{providerName} did not answer in time.");
        }
        catch (HttpRequestException ex)
        {
            return new LlmKeyCheck(LlmKeyCheckOutcome.Unavailable, null, $"{providerName} could not be reached ({ex.HttpRequestError}).");
        }
    }

    /// <summary>
    /// FR-71: the tool arguments as a JSON object for providers that take an object (Anthropic <c>input</c>, Ollama
    /// <c>arguments</c>); anything that isn't a JSON object becomes <c>{}</c>.
    /// </summary>
    public static JsonElement ObjectOrEmpty(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                return doc.RootElement.Clone();
            }
        }
        catch (JsonException)
        {
            // Not JSON: sent as an empty object (the tool already reported the bad arguments).
        }

        using var empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    /// <summary>
    /// FR-603: whether a listed model id names a text-generation chat model an agent can use with tools. Models endpoints
    /// that give no capabilities (OpenAI, xAI) list every kind of model, so embedding, image, audio, speech, transcription,
    /// realtime, moderation, search-only and similar models are recognised by their id and left out.
    /// </summary>
    public static bool IsChatModelId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return !NonChatModelMarkers.Any(marker => id.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] NonChatModelMarkers =
    [
        "embed", "image", "imagine", "dall-e", "sora", "video", "tts", "whisper", "audio", "speech", "voice", "transcribe",
        "realtime", "-live", "moderation", "search", "deep-research", "computer-use", "babbage", "davinci", "aqa", "ocr",
    ];

    /// <summary>A generated call id for providers that don't give one (Ollama): <c>call_{turn}_{index}</c>.</summary>
    public static string CallId(int turn, int index) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"call_{turn}_{index}");

    public static LlmProviderException Unreadable(string providerName, string what) =>
        new($"{providerName} returned an unexpected response: {what}.", transient: false);

    public static int Int(JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
            {
                return 0;
            }
        }

        return current.ValueKind == JsonValueKind.Number && current.TryGetInt32(out var value) ? Math.Max(0, value) : 0;
    }

    public static string? String(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// The failure for an HTTP error status: 401/403 get a fixed permanent message (NFR-SEC: never relay what the provider
    /// says about a rejected key, OpenAI echoes a fragment of it); other statuses carry the redacted provider message and
    /// are transient per <see cref="AgentRunRules.IsTransientStatus"/>.
    /// </summary>
    public static LlmProviderException StatusFailure(string providerName, int status, string body)
    {
        status = EffectiveStatus(status, body);
        if (status is 401 or 403)
        {
            return new LlmProviderException($"{providerName} rejected the API key (HTTP {status}).", transient: false, status);
        }

        var detail = ErrorDetail(body);
        return new LlmProviderException(
            detail is null ? $"{providerName} returned HTTP {status}." : $"{providerName} returned HTTP {status}: {detail}",
            AgentRunRules.IsTransientStatus(status),
            status);
    }

    /// <summary>The provider's error message (<c>{"error":{"message":…}}</c> or <c>{"error":"…"}</c>), with key-like
    /// tokens redacted (NFR-SEC), shortened.</summary>
    internal static string? ErrorDetail(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        string? message = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error))
            {
                message = error.ValueKind switch
                {
                    JsonValueKind.String => error.GetString(),
                    JsonValueKind.Object => String(error, "message") ?? String(error, "type"),
                    _ => null,
                };
            }

            message ??= String(doc.RootElement, "message");
        }
        catch (JsonException)
        {
            // Not JSON (e.g. a proxy's HTML page): no detail.
        }

        if (message is null)
        {
            return null;
        }

        var oneLine = SecretRedaction.Redact(message.ReplaceLineEndings(" ")).Trim();
        return oneLine.Length > MaxErrorDetailLength ? oneLine[..MaxErrorDetailLength] + "…" : oneLine;
    }
}
