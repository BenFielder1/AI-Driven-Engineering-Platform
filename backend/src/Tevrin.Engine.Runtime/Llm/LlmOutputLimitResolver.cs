using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>FR-160: the effective output token limit of an agent's LLM calls, per provider and model (§4.24).</summary>
public interface ILlmOutputLimits
{
    /// <summary>
    /// <see cref="LlmOutputLimits.Resolve"/> over the provider's catalog, the discovered limit of a model whose limit the
    /// catalog doesn't state (Anthropic <c>GET /v1/models/{id}</c>; Gemini and OpenRouter from their models list; looked up
    /// with <paramref name="apiKey"/>, cached; a failure is ignored), <c>Llm:MaxOutputTokensCeiling</c> and
    /// <c>Llm:MaxOutputTokens</c>.
    /// </summary>
    Task<int> ResolveAsync(LlmProvider provider, string model, string? apiKey, CancellationToken cancellationToken);
}

/// <summary>
/// FR-160: what Anthropic reports about a model: <c>max_tokens</c> of <c>GET {BaseUrl}/v1/models/{id}</c>, or <c>null</c>
/// when it can't be read. Behind an interface so tests never reach Anthropic (CLAUDE.md rule 10).
/// </summary>
public interface IAnthropicModelInfo
{
    /// <summary>The named HttpClient used for the lookup (tests swap its handler).</summary>
    const string HttpClientName = "anthropic-model-info";

    Task<int?> MaxOutputTokensAsync(string model, string apiKey, CancellationToken cancellationToken);
}

public sealed partial class LlmOutputLimitResolver(
    ILlmCatalog catalog,
    IAnthropicModelInfo anthropic,
    ILlmModelLister lister,
    ListedModelLimitCache listed,
    IOptions<LlmOptions> options,
    ILogger<LlmOutputLimitResolver> logger) : ILlmOutputLimits
{
    public async Task<int> ResolveAsync(LlmProvider provider, string model, string? apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var models = catalog.Catalog(provider);
        int? discovered = null;
        if (LlmOutputLimits.NeedsDiscovery(provider, model, models) && !string.IsNullOrWhiteSpace(apiKey))
        {
            discovered = provider == LlmProvider.Anthropic
                ? await anthropic.MaxOutputTokensAsync(model.Trim(), apiKey.Trim(), cancellationToken)
                : await ListedAsync(provider, model.Trim(), apiKey.Trim(), cancellationToken);
        }

        var settings = options.Value;
        return LlmOutputLimits.Resolve(provider, model, models, discovered, settings.MaxOutputTokensCeiling, settings.MaxOutputTokens);
    }

    /// <summary>§4.133: the model's maximum output from the provider's models list (Gemini, OpenRouter), kept 24 hours; a
    /// failed listing is ignored and not kept.</summary>
    private async Task<int?> ListedAsync(LlmProvider provider, string model, string apiKey, CancellationToken cancellationToken)
    {
        if (listed.TryGet(provider, model, out var cached))
        {
            return cached;
        }

        try
        {
            var models = await lister.ListAsync(provider, apiKey, cancellationToken);
            listed.Set(provider, models);
            return listed.TryGet(provider, model, out var found) ? found : null;
        }
        catch (LlmProviderException ex)
        {
            LogListFailed(logger, provider, model, ex.StatusCode);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Listing {Provider} models for the output limit of {Model} failed (status {StatusCode}); using the fallback output limit")]
    private static partial void LogListFailed(ILogger logger, LlmProvider provider, string model, int? statusCode);
}

/// <summary>§4.133, FR-160: the maximum output the Gemini and OpenRouter models lists give, kept 24 hours per provider and
/// model id (process-wide). A model the list gives no limit for isn't kept.</summary>
public sealed class ListedModelLimitCache(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private readonly ConcurrentDictionary<(LlmProvider Provider, string Model), (int MaxTokens, DateTimeOffset ExpiresAt)> _entries = new();

    public bool TryGet(LlmProvider provider, string model, out int maxTokens)
    {
        if (_entries.TryGetValue((provider, model.ToLowerInvariant()), out var entry) && entry.ExpiresAt > time.GetUtcNow())
        {
            maxTokens = entry.MaxTokens;
            return true;
        }

        maxTokens = 0;
        return false;
    }

    public void Set(LlmProvider provider, IEnumerable<Tevrin.Engine.Domain.Llm.ProviderListedModel> models)
    {
        ArgumentNullException.ThrowIfNull(models);
        var expiresAt = time.GetUtcNow() + Lifetime;
        foreach (var model in models)
        {
            if (model.MaxOutputTokens is > 0 and var maxTokens)
            {
                _entries[(provider, model.Id.ToLowerInvariant())] = (maxTokens, expiresAt);
            }
        }
    }
}

/// <summary>FR-160: discovered Anthropic model limits, kept 24 hours per model id (process-wide).</summary>
public sealed class AnthropicModelInfoCache(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private readonly ConcurrentDictionary<string, (int MaxTokens, DateTimeOffset ExpiresAt)> _entries = new(StringComparer.OrdinalIgnoreCase);

    public bool TryGet(string model, out int maxTokens)
    {
        if (_entries.TryGetValue(model, out var entry) && entry.ExpiresAt > time.GetUtcNow())
        {
            maxTokens = entry.MaxTokens;
            return true;
        }

        maxTokens = 0;
        return false;
    }

    public void Set(string model, int maxTokens) => _entries[model] = (maxTokens, time.GetUtcNow() + Lifetime);
}

/// <summary>
/// FR-160: <c>GET {BaseUrl}/v1/models/{id}</c> with the run's key, reading <c>max_tokens</c>. Successful lookups are cached
/// for 24 hours per model; failures (network, timeout, any non-2xx, an unreadable body) return <c>null</c> and aren't cached.
/// The key is never logged.
/// </summary>
public sealed partial class AnthropicModelInfo(
    IHttpClientFactory httpClients,
    IOptions<LlmOptions> options,
    AnthropicModelInfoCache cache,
    ILogger<AnthropicModelInfo> logger) : IAnthropicModelInfo
{
    public async Task<int?> MaxOutputTokensAsync(string model, string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(apiKey);
        if (cache.TryGet(model, out var cached))
        {
            return cached;
        }

        var baseUrl = options.Value.Providers.Anthropic.BaseUrl is { Length: > 0 } configured ? configured : AnthropicLlmProvider.DefaultBaseUrl;
        using var request = new HttpRequestMessage(HttpMethod.Get, LlmHttp.Combine(baseUrl, $"v1/models/{Uri.EscapeDataString(model)}"));
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", AnthropicLlmProvider.ApiVersion);

        // A short lookup (Llm:KeyCheckTimeout): it only refines the limit, so it must never hold up the run for long.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.KeyCheckTimeout);
        try
        {
            using var http = httpClients.CreateClient(IAnthropicModelInfo.HttpClientName);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                LogLookupFailed(logger, model, (int)response.StatusCode);
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("max_tokens", out var value)
                && value.TryGetInt32(out var maxTokens)
                && maxTokens > 0)
            {
                cache.Set(model, maxTokens);
                return maxTokens;
            }

            LogLookupFailed(logger, model, (int)response.StatusCode);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            var exceptionType = ex.GetType().Name;
            LogLookupError(logger, model, exceptionType);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Anthropic model {Model} limit lookup returned HTTP {Status} without max_tokens; using the fallback output limit")]
    private static partial void LogLookupFailed(ILogger logger, string model, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Anthropic model {Model} limit lookup failed ({ExceptionType}); using the fallback output limit")]
    private static partial void LogLookupError(ILogger logger, string model, string exceptionType);
}
