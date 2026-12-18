namespace Tevrin.Engine.Domain.Llm;

/// <summary>
/// FR-605: the token usage of one provider request. <see cref="InputTokens"/> counts every input token (uncached, read
/// from the cache and written to it: token budgets count every token); <see cref="CachedInputTokens"/> and
/// <see cref="CacheWriteTokens"/> are the parts read from and written to the provider's prompt cache.
/// </summary>
public readonly record struct LlmUsage(long InputTokens, long CachedInputTokens, long CacheWriteTokens, long OutputTokens)
{
    /// <summary>What the provider itself says the request cost in USD (OpenRouter's <c>usage.cost</c>, §4.133: its prices come
    /// from its API); when set it is the request's cost, whatever the catalog says.</summary>
    public decimal? ProviderCost { get; init; }

    /// <summary>The input tokens neither read from nor written to the cache (never below 0).</summary>
    public long UncachedInputTokens => Math.Max(0, InputTokens - CachedInputTokens - CacheWriteTokens);
}

/// <summary>
/// FR-605, §4.134: an agent run's usage as run pages show it. <see cref="CachedInputTokens"/> and
/// <see cref="CacheWriteTokens"/> are <c>null</c> on runs recorded before 1.1.0; <see cref="Cost"/> is <c>null</c> when the
/// model's price is unknown ("cost unknown", FR-602); <see cref="CachedShare"/> is the cached part of every input token
/// (0 to 1, 4 decimals), <c>null</c> when nothing was sent or the split wasn't recorded.
/// </summary>
public sealed record RunUsage(
    int InputTokens,
    int UncachedInputTokens,
    int? CachedInputTokens,
    int? CacheWriteTokens,
    int OutputTokens,
    decimal? Cost,
    double? CachedShare)
{
    /// <summary>FR-605: the usage of a stored run (<paramref name="inputTokens"/> counts every input token).</summary>
    public static RunUsage Of(int inputTokens, int? cachedInputTokens, int? cacheWriteTokens, int outputTokens, decimal? cost)
    {
        var uncached = Math.Max(0, inputTokens - (cachedInputTokens ?? 0) - (cacheWriteTokens ?? 0));
        double? share = cachedInputTokens is { } cached && inputTokens > 0
            ? Math.Round((double)Math.Min(cached, inputTokens) / inputTokens, 4, MidpointRounding.AwayFromZero)
            : null;
        return new RunUsage(inputTokens, uncached, cachedInputTokens, cacheWriteTokens, outputTokens, cost, share);
    }
}

/// <summary>
/// FR-605, §4.134: what a request costs, in USD. Cost = uncached × input + cached × cached price + written × write price +
/// output × output price (rates per million tokens). A long-prompt tier applies to the whole request when its total input
/// (uncached, cached and written) reaches the tier's threshold. Written tokens cost the write price where the provider has
/// one, else the input price; a write price the provider doesn't state makes the cost of a request that wrote to the cache
/// unknown. No price: unknown (<c>null</c>), never 0 (FR-602). A cost the provider reports for the request
/// (<see cref="LlmUsage.ProviderCost"/>) is taken as it is.
/// </summary>
public static class UsageCost
{
    /// <summary>Decimal places of a stored cost (<c>agent_runs.cost_estimate numeric(10,4)</c>).</summary>
    public const int Decimals = 4;

    /// <summary>The largest value <c>agent_runs.cost_estimate numeric(10,4)</c> can hold.</summary>
    public const decimal MaxStoredCost = 999_999.9999m;

    private const decimal PerMillion = 1_000_000m;

    /// <summary>The cost of one request at <paramref name="rate"/>, unrounded; <c>null</c> when it is unknown.</summary>
    public static decimal? Of(LlmUsage usage, ModelRate? rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(usage.InputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(usage.CachedInputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(usage.CacheWriteTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(usage.OutputTokens);
        if (usage.ProviderCost is { } reported)
        {
            return Math.Max(0m, reported);
        }

        if (rate is null)
        {
            return null;
        }

        var tier = rate.LongPrompt is { } longPrompt && usage.InputTokens >= longPrompt.FromInputTokens ? longPrompt : null;
        var input = tier?.Input ?? rate.Input;
        var output = tier?.Output ?? rate.Output;

        // A tier that states no cached rate gives no cache discount: its input rate applies.
        var cached = tier is null ? rate.CachedInput : tier.CachedInput ?? tier.Input;
        decimal write;
        if (usage.CacheWriteTokens == 0)
        {
            write = 0m;
        }
        else if (rate.CacheWriteUnknown)
        {
            return null;
        }
        else
        {
            write = (tier is null ? rate.CacheWrite : tier.CacheWrite) ?? input;
        }

        // The provider reports cached and written tokens inside its input total; a reading where they exceed it is clamped.
        var cachedTokens = Math.Min(usage.CachedInputTokens, usage.InputTokens);
        var writtenTokens = Math.Min(usage.CacheWriteTokens, usage.InputTokens - cachedTokens);
        var uncached = usage.InputTokens - cachedTokens - writtenTokens;
        return ((uncached * input) + (cachedTokens * cached) + (writtenTokens * write) + (usage.OutputTokens * output)) / PerMillion;
    }

    /// <summary>
    /// The cost of <paramref name="requests"/> (each priced on its own, so a long-prompt tier applies only to the requests
    /// that pass it), rounded to <see cref="Decimals"/> places and capped at <see cref="MaxStoredCost"/>; <c>null</c> when
    /// any request's cost is unknown. No requests cost 0.
    /// </summary>
    public static decimal? Of(IEnumerable<LlmUsage> requests, ModelRate? rate)
    {
        ArgumentNullException.ThrowIfNull(requests);
        var total = 0m;
        foreach (var request in requests)
        {
            if (Of(request, rate) is not { } cost)
            {
                return null;
            }

            total += cost;
        }

        return Math.Min(Math.Round(total, Decimals, MidpointRounding.AwayFromZero), MaxStoredCost);
    }

    /// <summary>A stored cost plus <paramref name="added"/>: unknown when either is unknown.</summary>
    public static decimal? Add(decimal? stored, decimal? added) =>
        stored is { } a && added is { } b ? Math.Min(a + b, MaxStoredCost) : null;
}
