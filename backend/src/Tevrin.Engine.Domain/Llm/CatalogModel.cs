using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Domain.Llm;

/// <summary>
/// FR-602, §4.133: a long-prompt tier. When a request's total input (uncached, cached and written) is at least
/// <see cref="FromInputTokens"/>, the whole request is priced at these rates (§4.134). USD per million tokens. A
/// <c>null</c> cached or write rate means the provider states none for the tier. <see cref="CacheWriteLong"/> is
/// Anthropic's 1-hour write for the tier, recorded for reference.
/// </summary>
public sealed record ModelPriceTier(long FromInputTokens, decimal Input, decimal Output, decimal? CachedInput, decimal? CacheWrite = null, decimal? CacheWriteLong = null);

/// <summary>
/// FR-602, §4.133: one price of a model, in USD per million tokens, applying from <see cref="From"/> (a UTC day;
/// <c>null</c>: always) until the next dated price. <see cref="CacheWrite"/> is the short (Anthropic 5-minute, OpenAI
/// 30-minute) cache-write rate, charged instead of the input rate for written tokens; <c>null</c> means written tokens
/// cost the input rate (the provider has no separate write rate). <see cref="CacheWriteUnknown"/> marks a write rate the
/// provider doesn't state, which M125's cost treats as unknown, never 0. <see cref="CacheWriteLong"/> is Anthropic's
/// 1-hour write, recorded for reference.
/// </summary>
public sealed record ModelRate(
    DateOnly? From,
    decimal Input,
    decimal CachedInput,
    decimal Output,
    decimal? CacheWrite = null,
    ModelPriceTier? LongPrompt = null,
    decimal? CacheWriteLong = null,
    bool CacheWriteUnknown = false)
{
    /// <summary>FR-605: no charge (local providers: Ollama, Fake).</summary>
    public static ModelRate Free { get; } = new(null, 0m, 0m, 0m);
}

/// <summary>
/// FR-602, §4.133: one model of the catalog. <see cref="MaxOutputTokens"/> <c>null</c>: the provider states no limit (the
/// provider's models endpoint, else <c>Llm:MaxOutputTokens</c>, applies). <see cref="MaxInputTokens"/>: an input limit
/// below the context window (OpenAI). <see cref="Prices"/> is empty only when <see cref="PriceUnknown"/>: a model with no
/// price shows "cost unknown", never 0. <see cref="InPicker"/> false: an older model kept so projects using it still run
/// and show cost. <see cref="RetiresOn"/>: the earliest announced retirement ("not sooner than") or shutdown date.
/// <see cref="Source"/>: the provider pages the values were read from.
/// </summary>
public sealed record CatalogModel(
    LlmProvider Provider,
    string Id,
    string Name,
    int ContextTokens,
    int? MaxOutputTokens,
    IReadOnlyList<ModelRate> Prices,
    string Source,
    bool Recommended = false,
    bool InPicker = true,
    DateOnly? RetiresOn = null,
    bool PriceUnknown = false,
    int? MaxInputTokens = null)
{
    /// <summary>FR-602: the price that applies on <paramref name="day"/> (the latest dated price on or before it, else the
    /// undated one), or <c>null</c> when the price is unknown.</summary>
    public ModelRate? PriceOn(DateOnly day) =>
        Prices.Where(p => p.From is null || p.From <= day).OrderBy(p => p.From ?? DateOnly.MinValue).LastOrDefault();

    /// <summary>The model as the existing catalog record (FR-158), with <paramref name="fallbackMaxOutputTokens"/> for a
    /// model whose output limit isn't stated.</summary>
    public LlmCatalogModel ToLlmCatalogModel(int fallbackMaxOutputTokens) =>
        new(Id, Name, MaxOutputTokens ?? fallbackMaxOutputTokens, ContextTokens, Recommended);
}

/// <summary>FR-603: how close a model is to its retirement date.</summary>
public enum ModelRetirement
{
    /// <summary>No date, or more than <see cref="ModelCatalogRules.RetiringSoonDays"/> days away.</summary>
    None = 0,

    /// <summary>Retiring within <see cref="ModelCatalogRules.RetiringSoonDays"/> days.</summary>
    Soon = 1,

    /// <summary>The date has passed (or is today).</summary>
    Retired = 2,
}

/// <summary>A model a provider's models endpoint lists for a key (FR-603), with what it says about it.
/// <see cref="Price"/>: OpenRouter's prices, converted to USD per million tokens.</summary>
public sealed record ProviderListedModel(string Id, string? Name = null, int? ContextTokens = null, int? MaxOutputTokens = null, ModelRate? Price = null);

/// <summary>One entry of <c>GET /api/me/connections/llm/{id}/models</c> (FR-603): the listed model and its catalog entry.</summary>
public sealed record ConnectionModel(ProviderListedModel Listed, CatalogModel? Catalog, ModelRetirement Retirement)
{
    public string Id => Listed.Id;

    /// <summary>§4.133: maximum output from the provider's models endpoint where it gives one, else the catalog.</summary>
    public int? MaxOutputTokens => Listed.MaxOutputTokens ?? Catalog?.MaxOutputTokens;

    public int? ContextTokens => Listed.ContextTokens ?? Catalog?.ContextTokens;
}

/// <summary>FR-602, FR-603: pure rules over the model catalog.</summary>
public static class ModelCatalogRules
{
    /// <summary>FR-603: a model retiring within this many days is flagged.</summary>
    public const int RetiringSoonDays = 30;

    /// <summary>FR-603: <see cref="ModelRetirement.Retired"/> on or after <paramref name="retiresOn"/>,
    /// <see cref="ModelRetirement.Soon"/> within <see cref="RetiringSoonDays"/> days of it, else none.</summary>
    public static ModelRetirement RetirementOf(DateOnly? retiresOn, DateOnly today) => retiresOn switch
    {
        null => ModelRetirement.None,
        { } day when day <= today => ModelRetirement.Retired,
        { } day when day.DayNumber - today.DayNumber <= RetiringSoonDays => ModelRetirement.Soon,
        _ => ModelRetirement.None,
    };

    /// <summary>
    /// FR-603: the models a key can use: those the provider lists, catalog models first (in catalog order), then the
    /// others by id (ordinal). Duplicate ids are listed once. Catalog models the provider doesn't list are left out.
    /// </summary>
    public static IReadOnlyList<ConnectionModel> ForConnection(
        IReadOnlyList<CatalogModel> catalog, IEnumerable<ProviderListedModel> listed, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(listed);
        var byId = new Dictionary<string, ProviderListedModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in listed)
        {
            if (!string.IsNullOrWhiteSpace(model.Id))
            {
                byId.TryAdd(model.Id.Trim(), model with { Id = model.Id.Trim() });
            }
        }

        var result = new List<ConnectionModel>();
        foreach (var entry in catalog)
        {
            if (byId.Remove(entry.Id, out var model))
            {
                result.Add(new ConnectionModel(model, entry, RetirementOf(entry.RetiresOn, today)));
            }
        }

        result.AddRange(byId.Values
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .Select(m => new ConnectionModel(m, null, ModelRetirement.None)));
        return result;
    }

    /// <summary>FR-602: a catalog entry that is wrong: no price without being marked unknown, a price that is marked
    /// unknown, a dated price list that isn't ordered, a recommended model outside the picker, or a negative rate.</summary>
    public static IReadOnlyList<string> Problems(CatalogModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var problems = new List<string>();
        if (model.Prices.Count == 0 && !model.PriceUnknown)
        {
            problems.Add($"{model.Id} has no price and isn't marked as unknown.");
        }

        if (model.Prices.Count > 0 && model.PriceUnknown)
        {
            problems.Add($"{model.Id} has a price but is marked as unknown.");
        }

        if (model.Prices.Count(p => p.From is null) > 1 || model.Prices.Where(p => p.From is not null).GroupBy(p => p.From).Any(g => g.Count() > 1))
        {
            problems.Add($"{model.Id} has two prices for the same day.");
        }

        if (model.Recommended && !model.InPicker)
        {
            problems.Add($"{model.Id} is recommended but not in the picker.");
        }

        foreach (var rate in model.Prices)
        {
            decimal?[] values = [rate.Input, rate.CachedInput, rate.Output, rate.CacheWrite, rate.CacheWriteLong, rate.LongPrompt?.Input, rate.LongPrompt?.Output, rate.LongPrompt?.CachedInput, rate.LongPrompt?.CacheWrite, rate.LongPrompt?.CacheWriteLong];
            if (values.Any(v => v < 0))
            {
                problems.Add($"{model.Id} has a negative rate.");
            }

            if (rate.CacheWriteUnknown && rate.CacheWrite is not null)
            {
                problems.Add($"{model.Id} has a cache-write rate marked as unknown.");
            }
        }

        if (model.ContextTokens < 1 || model.MaxOutputTokens is < 1 || model.MaxInputTokens is < 1)
        {
            problems.Add($"{model.Id} has a token limit below 1.");
        }

        return problems;
    }
}
