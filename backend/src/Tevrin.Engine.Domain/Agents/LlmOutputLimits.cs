using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Domain.Agents;

/// <summary>
/// One model of a provider's catalog (FR-158, §4.24, <c>Llm:Providers:&lt;P&gt;:Catalog:&lt;n&gt;</c>): its id, display name,
/// maximum output tokens per call, context window and whether it's the recommended choice.
/// </summary>
public sealed record LlmCatalogModel(string Id, string Name, int MaxOutputTokens, int ContextTokens, bool Recommended);

/// <summary>FR-160, §4.24: the effective output token limit of one LLM call.</summary>
public static class LlmOutputLimits
{
    /// <summary>
    /// §4.24 <c>LlmOutputLimits.Resolve</c>:
    /// <list type="number">
    /// <item><c>limit</c> = the catalog entry's <c>MaxOutputTokens</c> where the catalog states one; else, for a provider
    /// whose models endpoint gives one (<see cref="Discovers"/>: Anthropic <c>max_tokens</c>, Gemini
    /// <c>outputTokenLimit</c>, OpenRouter <c>top_provider.max_completion_tokens</c>, §4.133), the
    /// <paramref name="discovered"/> limit; else <paramref name="fallback"/> (<c>Llm:MaxOutputTokens</c>).</item>
    /// <item>With a <paramref name="ceiling"/> (<c>Llm:MaxOutputTokensCeiling</c>, ≥ 1), <c>limit = min(limit, ceiling)</c>.</item>
    /// </list>
    /// </summary>
    /// <param name="provider">The run's provider.</param>
    /// <param name="model">The model id of the call (matched case-insensitively, trimmed).</param>
    /// <param name="catalog">The provider's model catalog.</param>
    /// <param name="discovered">The provider-reported limit of a model whose limit the catalog doesn't state (used for
    /// <see cref="Discovers"/> providers only; <c>null</c>: not looked up or the lookup failed).</param>
    /// <param name="ceiling">The optional operator ceiling.</param>
    /// <param name="fallback">The limit for unlisted models.</param>
    public static int Resolve(LlmProvider provider, string model, IReadOnlyList<LlmCatalogModel> catalog, int? discovered, int? ceiling, int fallback)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var entry = Find(catalog, model);
        var limit = entry is not null && States(provider, model)
            ? entry.MaxOutputTokens
            : Discovers(provider) && discovered is > 0 ? discovered.Value : fallback;
        return ceiling is >= 1 ? Math.Min(limit, ceiling.Value) : limit;
    }

    /// <summary>FR-160, §4.133: the providers whose models endpoint gives a model's maximum output (Anthropic, Gemini,
    /// OpenRouter).</summary>
    public static bool Discovers(LlmProvider provider) =>
        provider is LlmProvider.Anthropic or LlmProvider.Gemini or LlmProvider.Openrouter;

    /// <summary>Whether the limit of <paramref name="model"/> should be asked of the provider: a <see cref="Discovers"/>
    /// provider's model that isn't in the catalog, or whose limit the model catalog doesn't state (§4.24 step 1, §4.133).</summary>
    public static bool NeedsDiscovery(LlmProvider provider, string model, IReadOnlyList<LlmCatalogModel> catalog) =>
        Discovers(provider) && (Find(catalog, model) is null || !States(provider, model));

    /// <summary>Whether the model catalog states <paramref name="model"/>'s limit (§4.133: not "from the API" or "not
    /// stated"); operator catalog entries always do.</summary>
    private static bool States(LlmProvider provider, string model) =>
        Llm.ModelCatalog.Find(provider, model) is not { MaxOutputTokens: null };

    /// <summary>The catalog entry of <paramref name="model"/> (case-insensitive, trimmed), or <c>null</c>.</summary>
    public static LlmCatalogModel? Find(IReadOnlyList<LlmCatalogModel> catalog, string? model)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var id = model?.Trim();
        return string.IsNullOrEmpty(id) ? null : catalog.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
    }
}
