using Tevrin.Engine.Domain.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>FR-605, §4.134: usage and cost, priced at the catalog's rate on the run's date (§4.133).</summary>
public sealed class UsageCostTests
{
    private static readonly DateOnly Day = ModelCatalog.CheckedOn;

    private static ModelRate Rate(string model, DateOnly? day = null) => ModelCatalog.Find(model)!.PriceOn(day ?? Day)!;

    [Fact]
    public void FR605_section_4_134_worked_example_costs_0_38()
    {
        // claude-sonnet-5-5: 20,000 uncached, 400,000 cached, 100,000 written, 5,000 output.
        var usage = new LlmUsage(InputTokens: 520_000, CachedInputTokens: 400_000, CacheWriteTokens: 100_000, OutputTokens: 5_000);

        Assert.Equal(20_000, usage.UncachedInputTokens);
        Assert.Equal(0.38m, UsageCost.Of([usage], Rate("claude-sonnet-5-5")));
    }

    [Fact]
    public void FR605_section_4_134_without_caching_the_same_input_costs_1_09()
    {
        Assert.Equal(1.09m, UsageCost.Of([new LlmUsage(520_000, 0, 0, 5_000)], Rate("claude-sonnet-5-5")));
    }

    [Fact]
    public void FR605_the_long_prompt_tier_applies_to_the_whole_request_once_its_total_input_passes_the_threshold()
    {
        var haiku = Rate("claude-haiku-5-5");

        // 100,000 input (cache reads and writes counted) stays on the base rates: 0.10 × 0.06 + 0.01 × 0.03 + 0.125 × 0.01.
        Assert.Equal(0.0076m, UsageCost.Of([new LlmUsage(100_000, 30_000, 10_000, 0)], haiku));

        // 100,001 passes it: every token at 0.50 / 0.05 / 0.625 / 2.50, cached and written ones too.
        Assert.Equal(0.0378m, UsageCost.Of([new LlmUsage(100_001, 30_000, 10_000, 1)], haiku));
        Assert.Equal(0.0300005m + 0.0015m + 0.00625m + 0.0000025m, UsageCost.Of(new LlmUsage(100_001, 30_000, 10_000, 1), haiku));
    }

    [Fact]
    public void FR605_each_request_is_priced_on_its_own_so_the_tier_applies_only_to_requests_that_pass_it()
    {
        var sol = Rate("gpt-6.2-sol");

        // Two 200,000-token requests stay under 272,000 each: 2 × 0.40.
        Assert.Equal(0.80m, UsageCost.Of([new LlmUsage(200_000, 0, 0, 0), new LlmUsage(200_000, 0, 0, 0)], sol));

        // One 300,000-token request is over it: 300,000 × 4.
        Assert.Equal(1.20m, UsageCost.Of([new LlmUsage(300_000, 0, 0, 0)], sol));

        // xAI's tier starts at 200,000 ("200K and over").
        Assert.Equal(0.80m, UsageCost.Of([new LlmUsage(200_000, 0, 0, 0)], Rate("grok-4.7")));
        Assert.Equal(0.398m, UsageCost.Of([new LlmUsage(199_000, 0, 0, 0)], Rate("grok-4.7")));
    }

    [Fact]
    public void FR605_the_price_on_the_runs_date_applies()
    {
        var usage = new LlmUsage(1_000_000, 0, 0, 1_000_000);

        // gemini-3.8-flash's prices double on 2027-01-01.
        Assert.Equal(4.50m, UsageCost.Of([usage], Rate("gemini-3.8-flash", new DateOnly(2026, 12, 31))));
        Assert.Equal(9.00m, UsageCost.Of([usage], Rate("gemini-3.8-flash", new DateOnly(2027, 1, 1))));

        // Gemini 4 cache writes cost the input rate until 2027-01-11 and 1.25× input from 2027-01-12.
        var written = new LlmUsage(1_000_000, 0, 1_000_000, 0);
        Assert.Equal(4m, UsageCost.Of([written], Rate("gemini-4-carbon", new DateOnly(2027, 1, 11))));
        Assert.Equal(5m, UsageCost.Of([written], Rate("gemini-4-carbon", new DateOnly(2027, 1, 12))));
    }

    [Fact]
    public void FR605_an_unknown_price_is_an_unknown_cost_never_0()
    {
        var usage = new LlmUsage(1_000, 0, 0, 1_000);

        Assert.Null(UsageCost.Of(usage, null));
        Assert.Null(UsageCost.Of([usage], null));
        Assert.Null(UsageCost.Add(0.5m, null));
        Assert.Null(UsageCost.Add(null, 0.5m));
        Assert.Equal(0.75m, UsageCost.Add(0.5m, 0.25m));

        // gpt-6-astra states no cache-write price: a request that wrote to the cache has an unknown cost; one that didn't is known.
        var astra = Rate("gpt-6-astra");
        Assert.Null(UsageCost.Of([new LlmUsage(10_000, 0, 1_000, 0)], astra));
        Assert.Equal(0.1m, UsageCost.Of([new LlmUsage(10_000, 0, 0, 0)], astra));
    }

    [Fact]
    public void FR605_a_cost_the_provider_reports_is_taken_as_it_is()
    {
        var reported = new LlmUsage(300_000, 0, 0, 1_000) { ProviderCost = 0.0123m };

        Assert.Equal(0.0123m, UsageCost.Of(reported, null));
        Assert.Equal(0.0123m, UsageCost.Of(reported, Rate("gpt-6.2-sol")));
        Assert.Null(UsageCost.Of([reported, new LlmUsage(10, 0, 0, 0)], null));
    }

    [Fact]
    public void FR605_a_local_model_costs_nothing()
    {
        Assert.Equal(0m, UsageCost.Of([new LlmUsage(500_000, 100_000, 50_000, 10_000)], ModelRate.Free));
    }

    [Fact]
    public void FR605_no_requests_cost_0_and_a_cost_is_rounded_to_4_places_and_capped()
    {
        Assert.Equal(0m, UsageCost.Of([], Rate("claude-opus-5-5")));
        Assert.Equal(0.0001m, UsageCost.Of([new LlmUsage(25, 0, 0, 0)], Rate("claude-opus-5-5")));
        Assert.Equal(UsageCost.MaxStoredCost, UsageCost.Of([new LlmUsage(long.MaxValue / 2, 0, 0, 0)], Rate("claude-opus-5-5")));
    }

    [Fact]
    public void FR605_run_usage_splits_input_and_gives_the_cached_share()
    {
        var usage = RunUsage.Of(inputTokens: 520_000, cachedInputTokens: 400_000, cacheWriteTokens: 100_000, outputTokens: 5_000, cost: 0.38m);

        Assert.Equal((20_000, 400_000, 100_000, 5_000, 0.38m, 0.7692), (usage.UncachedInputTokens, usage.CachedInputTokens, usage.CacheWriteTokens, usage.OutputTokens, usage.Cost, usage.CachedShare));
    }

    [Fact]
    public void FR605_a_run_recorded_before_1_1_0_has_no_split_and_no_share()
    {
        var usage = RunUsage.Of(inputTokens: 1_000, cachedInputTokens: null, cacheWriteTokens: null, outputTokens: 10, cost: 0.01m);

        Assert.Equal((1_000, (int?)null, (int?)null, (double?)null), (usage.UncachedInputTokens, usage.CachedInputTokens, usage.CacheWriteTokens, usage.CachedShare));
        Assert.Null(RunUsage.Of(0, 0, 0, 0, null).CachedShare);
    }
}
