using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Runtime.Llm;

public enum LlmRole
{
    User = 0,
    Assistant = 1,
}

/// <summary>One conversation turn sent to a provider.</summary>
public sealed record LlmMessage(LlmRole Role, string Content);

/// <summary>
/// A completion request (FR-22). <see cref="ApiKey"/> is the resolved credential (project key, else system key) and
/// is excluded from <see cref="ToString"/> so it can't leak into logs. <see cref="Agent"/> lets the Fake provider pick
/// an agent-specific responder; real providers ignore it.
/// </summary>
public sealed class LlmRequest
{
    public required string Model { get; init; }

    public required string System { get; init; }

    public required IReadOnlyList<LlmMessage> Messages { get; init; }

    /// <summary>
    /// FR-160: the call's output token limit (<c>max_tokens</c>, <c>max_completion_tokens</c>, <c>num_predict</c>), resolved
    /// per provider and model by the agent runner (<see cref="ILlmOutputLimits"/>). Unset: the provider uses
    /// <c>Llm:MaxOutputTokens</c>.
    /// </summary>
    public int? MaxTokens { get; init; }

    /// <summary>
    /// FR-162: the model's context window in tokens (the catalog's <c>ContextTokens</c>), used to stop continuing a cut-off
    /// answer before the next request would overflow it (<see cref="LlmToolLoop"/>). <c>null</c> or 0: unknown, not checked.
    /// Providers don't send it.
    /// </summary>
    public int? ContextTokens { get; init; }

    public string? Agent { get; init; }

    /// <summary>The hosted provider's credential. Never logged or persisted.</summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// FR-604, §4.134 (set from M125): a stable prompt-cache key (a hash of project and agent). OpenAI and xAI send it as
    /// <c>prompt_cache_key</c> (OpenAI always asks <c>prompt_cache_options.ttl: "30m"</c>); other providers ignore it.
    /// <c>null</c>: nothing is sent.
    /// </summary>
    public string? CacheKey { get; init; }

    /// <summary>
    /// FR-604, §4.134 (set from M125): <see cref="System"/> split into its stable parts (role and rules, project material,
    /// the step's own material), whose concatenation is <see cref="System"/>. Anthropic sends them as separate system blocks
    /// with a cache marker after each; other providers send <see cref="System"/>. <c>null</c>: one block, no markers.
    /// </summary>
    public IReadOnlyList<string>? SystemParts { get; init; }

    /// <summary>
    /// FR-604, §4.134: the first message is stable material (project material and the step's or stage's own material, kept
    /// in the user message where a golden file freezes the prompt's text and order) that never changes between turns.
    /// Anthropic puts a cache marker on it; other providers ignore it.
    /// </summary>
    public bool FirstMessageStable { get; init; }

    /// <summary>This request with <paramref name="messages"/> instead of its messages; every other value is kept.</summary>
    public LlmRequest WithMessages(IReadOnlyList<LlmMessage> messages) => new()
    {
        Model = Model,
        System = System,
        Messages = messages,
        MaxTokens = MaxTokens,
        ContextTokens = ContextTokens,
        Agent = Agent,
        ApiKey = ApiKey,
        CacheKey = CacheKey,
        SystemParts = SystemParts,
        FirstMessageStable = FirstMessageStable,
    };

    public override string ToString() => $"LlmRequest {{ Model = {Model}, Agent = {Agent}, Messages = {Messages.Count}, MaxTokens = {MaxTokens}, ContextTokens = {ContextTokens} }}";
}

/// <summary>
/// A provider's answer: the text and the token usage it reported. <see cref="InputTokens"/> counts every input token
/// (uncached, read from the cache and written to it, FR-605: budgets count every token); <see cref="CachedInputTokens"/>
/// and <see cref="CacheWriteTokens"/> are the parts read from and written to the provider's prompt cache (FR-598), 0 when
/// the provider reports none.
/// </summary>
public sealed record LlmCompletion(string Text, int InputTokens, int OutputTokens, string StopReason)
{
    public int CachedInputTokens { get; init; }

    public int CacheWriteTokens { get; init; }

    /// <summary>FR-605: what the provider says the request cost in USD (OpenRouter's <c>usage.cost</c>); <c>null</c> when it
    /// doesn't say, and the catalog's price applies.</summary>
    public decimal? ProviderCost { get; init; }
}

/// <summary>
/// A failed provider call (FR-25). <see cref="Transient"/> failures (timeouts, connection errors, 408/425/429/5xx) are
/// retried by the job worker; others (auth, validation, unknown model, missing key) fail the run at once.
/// <see cref="Exception.Message"/> never contains credentials.
/// </summary>
public sealed class LlmProviderException : Exception
{
    public LlmProviderException()
        : this("The LLM provider call failed.", transient: true)
    {
    }

    public LlmProviderException(string message)
        : this(message, transient: true)
    {
    }

    public LlmProviderException(string message, Exception innerException)
        : base(message, innerException)
    {
        Transient = true;
        ErrorCode = EngineErrorCodes.ProviderError;
    }

    public LlmProviderException(string message, bool transient, int? statusCode = null, string? errorCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Transient = transient;
        StatusCode = statusCode;
        ErrorCode = errorCode ?? EngineErrorCodes.ProviderError;
    }

    public bool Transient { get; }

    /// <summary>The provider's HTTP status, when it answered.</summary>
    public int? StatusCode { get; }

    /// <summary><c>PROVIDER_ERROR</c> or <c>PROVIDER_NOT_CONFIGURED</c>.</summary>
    public string ErrorCode { get; }
}

/// <summary>
/// The one LLM abstraction (FR-22, FR-598, CLAUDE.md rule 10). Implementations: Anthropic, OpenAI, Gemini, xAI, Mistral,
/// OpenRouter, Ollama and Fake. Called only
/// by the agent runner (background jobs), never from endpoints. Failures throw <see cref="LlmProviderException"/>.
/// </summary>
public interface ILlmProvider
{
    LlmProvider Kind { get; }

    Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken);
}

/// <summary>The provider, model and credential an agent run uses (FR-22). <see cref="CredentialId"/> is the bound
/// connection the key came from (FR-79), <c>null</c> for a system key or a provider without one.</summary>
public sealed record ResolvedLlm(LlmProvider Provider, string Model, string? ApiKey, Guid? CredentialId = null)
{
    /// <summary>The hosted providers need a key; without one, or with <see cref="Disabled"/>, the run fails as
    /// <c>PROVIDER_NOT_CONFIGURED</c>.</summary>
    public bool IsConfigured => !Disabled && (!LlmProviderKeys.Required(Provider) || !string.IsNullOrWhiteSpace(ApiKey));

    /// <summary>FR-157, §4.115 (1.0.0): the provider is turned off on this deployment (e.g. after an app bound it), so
    /// nothing is called.</summary>
    public bool Disabled { get; init; }

    /// <summary>Why a run with this resolution can't call its provider (when <see cref="IsConfigured"/> is false).</summary>
    public string NotConfiguredMessage => Disabled
        ? $"The {Provider.ToWire()} AI provider is turned off on this server."
        : $"No API key is configured for {Provider.ToWire()}.";

    /// <summary>§4.115 (1.0.0): for an app workspace's run, the models the binding's provider offers: an agent's own
    /// <c>model</c> applies only when it is one of them, else <see cref="Model"/>. <c>null</c>: any agent model applies.</summary>
    public IReadOnlyCollection<string>? OfferedModels { get; init; }

    /// <summary>The model an agent with preference <paramref name="agentModel"/> runs on (§4.115).</summary>
    public string ModelFor(string? agentModel) =>
        agentModel is null || (OfferedModels is { } offered && !offered.Contains(agentModel, StringComparer.Ordinal)) ? Model : agentModel;

    public override string ToString() => $"ResolvedLlm {{ Provider = {Provider.ToWire()}, Model = {Model}, HasApiKey = {ApiKey is not null}, CredentialId = {CredentialId} }}";
}

/// <summary>The key a run of a project uses (FR-79, D-V2-5) and the connection it came from (<c>null</c> for a system key).
/// <see cref="ToString"/> never shows the key.</summary>
public sealed record LlmKey(string? ApiKey, Guid? CredentialId)
{
    public static LlmKey None { get; } = new(null, null);

    public override string ToString() => $"LlmKey {{ HasApiKey = {ApiKey is not null}, CredentialId = {CredentialId} }}";
}

/// <summary>The result of checking a key with the provider (FR-78).</summary>
public enum LlmKeyCheckOutcome
{
    /// <summary>The provider accepted the key.</summary>
    Valid = 0,

    /// <summary>The provider rejected the key (HTTP 401/403): <c>CREDENTIAL_INVALID</c>.</summary>
    Rejected = 1,

    /// <summary>The provider could not be reached or failed (network, timeout, 429, 5xx, other statuses): <c>UPSTREAM_ERROR</c>.</summary>
    Unavailable = 2,
}

/// <summary>A key check's outcome, the provider's HTTP status (when it answered) and a message that never holds the key.</summary>
public sealed record LlmKeyCheck(LlmKeyCheckOutcome Outcome, int? StatusCode, string Message);

/// <summary>
/// FR-78, FR-598: validates a hosted provider's key with a minimal authenticated call (the provider's list-models or key
/// endpoint) through the provider's typed HttpClient, at its fixed host (never a user-supplied URL). No completion is
/// requested, so no tokens are spent.
/// </summary>
public interface ILlmKeyValidator
{
    Task<LlmKeyCheck> CheckAsync(LlmProvider provider, string apiKey, CancellationToken cancellationToken);
}

/// <summary>
/// FR-78, FR-598, FR-603: the key-holding side of a hosted provider: checking a key and listing the models it can use.
/// Both call the provider's fixed host through its typed HttpClient.
/// </summary>
public interface IHostedLlmProvider : ILlmProvider
{
    /// <summary>FR-78: a minimal authenticated call; the response body is never relayed.</summary>
    Task<LlmKeyCheck> CheckKeyAsync(string apiKey, CancellationToken cancellationToken);

    /// <summary>
    /// FR-603: the models the key can use, from the provider's models endpoint (all pages). Failures throw
    /// <see cref="LlmProviderException"/>: a rejected key with <see cref="LlmProviderException.StatusCode"/> 401 or 403.
    /// </summary>
    Task<IReadOnlyList<Tevrin.Engine.Domain.Llm.ProviderListedModel>> ListModelsAsync(string apiKey, CancellationToken cancellationToken);
}
