using System.Text.Json;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>FR-602, FR-603, §4.133: the model catalog's values and rules.</summary>
public sealed class ModelCatalogTests
{
    private static readonly string[] OpenAiPickerModels = ["gpt-6.3-astra", "gpt-6.2-sol", "gpt-6.1-terra", "gpt-6-luna"];

    public static TheoryData<string> CatalogIds => [.. ModelCatalog.All.Select(m => m.Id)];

    [Theory]
    [MemberData(nameof(CatalogIds))]
    public void FR602_every_catalog_model_has_a_price_or_is_marked_unknown(string id)
    {
        var model = ModelCatalog.Find(id)!;

        Assert.Empty(ModelCatalogRules.Problems(model));
        Assert.True(model.PriceUnknown || model.PriceOn(ModelCatalog.CheckedOn) is not null);
        Assert.False(string.IsNullOrWhiteSpace(model.Source));
        Assert.DoesNotContain("{id}", model.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void FR602_a_model_with_no_price_that_isnt_marked_unknown_fails()
    {
        var unpriced = new CatalogModel(LlmProvider.Openai, "gpt-x", "GPT X", 1000, 100, [], "test");

        Assert.Contains("gpt-x has no price and isn't marked as unknown.", ModelCatalogRules.Problems(unpriced));
        Assert.Empty(ModelCatalogRules.Problems(unpriced with { PriceUnknown = true }));
        Assert.Null((unpriced with { PriceUnknown = true }).PriceOn(ModelCatalog.CheckedOn));
    }

    [Fact]
    public void FR602_section_4_133_values()
    {
        Assert.Equal(new DateOnly(2026, 12, 17), ModelCatalog.CheckedOn);
        Assert.Equal(new ModelRate(null, 2m, 0.10m, 10m, CacheWrite: 2.50m, CacheWriteLong: 4m), Price("claude-sonnet-5-5", 2026, 12, 17));
        var haiku = Price("claude-haiku-5-5", 2026, 12, 17);
        Assert.Equal(new ModelPriceTier(100_001, 0.50m, 2.50m, 0.05m, 0.625m, 1m), haiku.LongPrompt);
        Assert.Equal(new ModelPriceTier(272_001, 16m, 60m, 0.80m, 20m), Price("gpt-6.3-astra", 2026, 12, 17).LongPrompt);
        Assert.Equal(1.25m, Price("gpt-6.1-terra", 2026, 12, 17).CacheWrite);
        Assert.Equal(
            [20m, 5m, 2.50m, 0.25m],
            OpenAiPickerModels.Select(id => Price(id, 2026, 12, 17).LongPrompt!.CacheWrite!.Value));
        Assert.All(
            ModelCatalog.For(LlmProvider.Openai).Where(m => m.Prices[0].LongPrompt?.CacheWrite is not null),
            m => Assert.Equal(m.Prices[0].LongPrompt!.Input * 1.25m, m.Prices[0].LongPrompt!.CacheWrite));
        Assert.True(Price("gpt-6-astra", 2026, 12, 17).CacheWriteUnknown);
        Assert.Equal(new ModelPriceTier(200_000, 4m, 12m, 1m), Price("grok-4.7", 2026, 12, 17).LongPrompt);
        Assert.Equal((922_000, 1_050_000, 128_000), (ModelCatalog.Find("gpt-6.2-sol")!.MaxInputTokens, ModelCatalog.Find("gpt-6.2-sol")!.ContextTokens, ModelCatalog.Find("gpt-6.2-sol")!.MaxOutputTokens));
        Assert.Null(ModelCatalog.Find("grok-4.3")!.MaxOutputTokens);
        Assert.Null(ModelCatalog.Find("mistral-large-4-0")!.MaxOutputTokens);
        Assert.All(ModelCatalog.For(LlmProvider.Gemini), m => Assert.Equal((1_048_576, (int?)null), (m.ContextTokens, m.MaxOutputTokens)));
        Assert.Contains("https://developers.openai.com/api/docs/models/gpt-6.2-sol", ModelCatalog.Find("gpt-6.2-sol")!.Source, StringComparison.Ordinal);
        Assert.Equal((200_000, 64_000), (ModelCatalog.Find("claude-haiku-4-5")!.ContextTokens, ModelCatalog.Find("claude-haiku-4-5")!.MaxOutputTokens));
        Assert.Equal(new DateOnly(2027, 9, 22), ModelCatalog.Find("claude-opus-5-5")!.RetiresOn);
    }

    [Theory]
    [InlineData("gemini-4-carbon", 2027, 1, 11, null)]
    [InlineData("gemini-4-carbon", 2027, 1, 12, "5")]
    [InlineData("gemini-4-neon", 2027, 1, 12, "3.75")]
    [InlineData("gemini-4-hydrogen", 2027, 1, 12, "1.875")]
    public void FR602_Gemini_4_cache_writes_cost_1_25x_input_from_2027_01_12(string id, int year, int month, int day, string? write) =>
        Assert.Equal(write is null ? null : decimal.Parse(write, System.Globalization.CultureInfo.InvariantCulture), Price(id, year, month, day).CacheWrite);

    [Fact]
    public void FR602_Gemini_3_8_Flash_prices_double_on_2027_01_01()
    {
        Assert.Equal((0.75m, 0.075m, 3.75m), Triple(Price("gemini-3.8-flash", 2026, 12, 31)));
        Assert.Equal((1.50m, 0.15m, 7.50m), Triple(Price("gemini-3.8-flash", 2027, 1, 1)));
    }

    [Fact]
    public void FR602_the_older_models_leave_the_picker_and_keep_a_price()
    {
        string[] older = ["claude-fable-5-1", "claude-opus-5", "claude-sonnet-5", "claude-haiku-4-5", "gpt-6-astra", "gpt-6.1-sol"];

        Assert.Equal(older.Order(StringComparer.Ordinal), ModelCatalog.All.Where(m => !m.InPicker).Select(m => m.Id).Order(StringComparer.Ordinal));
        Assert.All(older, id => Assert.NotNull(ModelCatalog.Find(id)!.PriceOn(ModelCatalog.CheckedOn)));
    }

    [Fact]
    public void FR602_one_recommended_model_per_provider_except_OpenRouter_and_ids_are_unique()
    {
        Assert.Equal(
            ["claude-opus-5-5", "gpt-6.2-sol", "gemini-4-carbon", "grok-4.7", "mistral-large-4-0"],
            ModelCatalog.All.Where(m => m.Recommended).Select(m => m.Id));
        Assert.Empty(ModelCatalog.For(LlmProvider.Openrouter));
        Assert.Equal(ModelCatalog.All.Count, ModelCatalog.All.Select(m => m.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void FR603_the_catalog_ids_file_for_the_drift_workflow_matches_the_catalog()
    {
        var path = Path.Combine(RepoRoot(), "backend", "src", "Tevrin.Engine.Domain", "Llm", "catalog-ids.json");
        var file = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path))!;

        Assert.Equal(ModelCatalog.IdsByProvider().Keys, file.Keys);
        foreach (var (provider, ids) in ModelCatalog.IdsByProvider())
        {
            Assert.Equal(ids, file[provider]);
        }
    }

    [Theory]
    [InlineData(null, ModelRetirement.None)]
    [InlineData("2027-02-01", ModelRetirement.None)]
    [InlineData("2027-01-16", ModelRetirement.Soon)]
    [InlineData("2027-01-06", ModelRetirement.Soon)]
    [InlineData("2026-12-17", ModelRetirement.Retired)]
    [InlineData("2026-11-01", ModelRetirement.Retired)]
    public void FR603_retiring_within_30_days_or_retired_is_flagged(string? retiresOn, ModelRetirement expected) =>
        Assert.Equal(expected, ModelCatalogRules.RetirementOf(retiresOn is null ? null : DateOnly.Parse(retiresOn, System.Globalization.CultureInfo.InvariantCulture), new DateOnly(2026, 12, 17)));

    [Fact]
    public void FR603_a_model_retiring_in_20_days_is_flagged_soon()
    {
        var today = new DateOnly(2027, 9, 2);

        Assert.Equal(ModelRetirement.Soon, ModelCatalogRules.RetirementOf(ModelCatalog.Find("claude-opus-5-5")!.RetiresOn, today));
    }

    [Fact]
    public void FR603_catalog_models_come_first_then_the_others_by_id_and_unlisted_catalog_models_are_left_out()
    {
        ProviderListedModel[] listed = [new("gpt-image-9"), new("gpt-6.2-sol"), new("gpt-6-astra"), new("babbage-3"), new("gpt-6.3-astra"), new("GPT-6.2-SOL")];

        var models = ModelCatalogRules.ForConnection(ModelCatalog.For(LlmProvider.Openai), listed, new DateOnly(2026, 12, 17));

        Assert.Equal(["gpt-6.3-astra", "gpt-6.2-sol", "gpt-6-astra", "babbage-3", "gpt-image-9"], models.Select(m => m.Id));
        Assert.Equal([true, true, true, false, false], models.Select(m => m.Catalog is not null));
        Assert.DoesNotContain(models, m => m.Id == "gpt-6-luna");
    }

    [Fact]
    public void FR603_limits_come_from_the_providers_list_where_it_gives_them_else_the_catalog()
    {
        var models = ModelCatalogRules.ForConnection(
            ModelCatalog.For(LlmProvider.Xai),
            [new ProviderListedModel("grok-4.7", MaxOutputTokens: 30_000), new ProviderListedModel("grok-4.3")],
            new DateOnly(2026, 12, 17));

        Assert.Equal([(30_000, 500_000), ((int?)null, 1_000_000)], models.Select(m => (m.MaxOutputTokens, m.ContextTokens)));
    }

    [Fact]
    public void FR598_the_hosted_providers_need_a_key_and_are_listed_before_Ollama_and_Fake()
    {
        Assert.All(LlmProviderKeys.DisplayOrder.Take(6), p => Assert.True(LlmProviderKeys.Required(p)));
        Assert.Equal([LlmProvider.Ollama, LlmProvider.Fake], LlmProviderKeys.DisplayOrder.Skip(6));
        Assert.Equal(Enum.GetValues<LlmProvider>().Order(), LlmProviderKeys.DisplayOrder.Order());
    }

    private static ModelRate Price(string id, int year, int month, int day) =>
        ModelCatalog.Find(id)!.PriceOn(new DateOnly(year, month, day))!;

    private static (decimal, decimal, decimal) Triple(ModelRate rate) => (rate.Input, rate.CachedInput, rate.Output);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "backend", "Tevrin.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("The repository root wasn't found.");
    }
}
