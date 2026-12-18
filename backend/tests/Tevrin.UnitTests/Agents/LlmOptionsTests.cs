using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Llm;

namespace Tevrin.UnitTests.Agents;

/// <summary>FR-157, FR-158, FR-160: start-up validation of the LLM configuration, the catalog and the output limit resolver.</summary>
public sealed class LlmOptionsTests
{
    private static Dictionary<string, string?> Base() => new()
    {
        ["Llm:DefaultProvider"] = "anthropic",
        ["Llm:Providers:Anthropic:DefaultModel"] = "claude-opus-5-5",
        ["Llm:Providers:OpenAI:DefaultModel"] = "gpt-6-astra",
        ["Llm:Providers:Ollama:DefaultModel"] = "qwen2.5-coder",
        ["Llm:Providers:Fake:DefaultModel"] = "fake-1",
        ["Llm:Providers:Anthropic:Catalog:0:Id"] = "claude-opus-5-5",
        ["Llm:Providers:Anthropic:Catalog:0:Name"] = "Claude Opus 5.5",
        ["Llm:Providers:Anthropic:Catalog:0:MaxOutputTokens"] = "128000",
        ["Llm:Providers:Anthropic:Catalog:0:ContextTokens"] = "1000000",
        ["Llm:Providers:Anthropic:Catalog:0:Recommended"] = "true",
        ["Llm:Providers:Anthropic:Catalog:1:Id"] = "claude-haiku-4-5",
        ["Llm:Providers:Anthropic:Catalog:1:MaxOutputTokens"] = "64000",
        ["Llm:Providers:Anthropic:Catalog:1:ContextTokens"] = "200000",
    };

    private static ServiceProvider Services(Dictionary<string, string?> settings, IAnthropicModelInfo? anthropic = null, ILlmModelLister? lister = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddTevrinInfrastructure(configuration);
        if (anthropic is not null)
        {
            services.AddScoped(_ => anthropic);
        }

        if (lister is not null)
        {
            services.AddScoped(_ => lister);
        }

        return services.BuildServiceProvider();
    }

    private static string[] Failures(Dictionary<string, string?> settings)
    {
        using var services = Services(settings);
        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<LlmOptions>>().Value);
        return [.. ex.Failures];
    }

    private static Dictionary<string, string?> With(params (string Key, string? Value)[] overrides)
    {
        var settings = Base();
        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        return settings;
    }

    // ------------------------------------------------------------------ validation (FR-157, FR-158, FR-160)

    [Fact]
    public void FR157_The_shipped_shape_with_every_provider_enabled_is_valid()
    {
        using var services = Services(Base());

        var options = services.GetRequiredService<IOptions<LlmOptions>>().Value;

        Assert.True(options.Providers.Fake.Enabled);
        Assert.Null(options.MaxOutputTokensCeiling);
    }

    [Fact]
    public void FR157_Startup_fails_when_no_provider_is_enabled()
    {
        var failures = Failures(With(
            ("Llm:Providers:Anthropic:Enabled", "false"),
            ("Llm:Providers:OpenAI:Enabled", "false"),
            ("Llm:Providers:Gemini:Enabled", "false"),
            ("Llm:Providers:Xai:Enabled", "false"),
            ("Llm:Providers:Mistral:Enabled", "false"),
            ("Llm:Providers:OpenRouter:Enabled", "false"),
            ("Llm:Providers:Ollama:Enabled", "false"),
            ("Llm:Providers:Fake:Enabled", "false")));

        Assert.Contains(failures, f => f.Contains("At least one LLM provider must be enabled", StringComparison.Ordinal));
    }

    [Fact]
    public void FR157_Startup_fails_when_the_default_provider_is_disabled()
    {
        var failures = Failures(With(("Llm:DefaultProvider", "fake"), ("Llm:Providers:Fake:Enabled", "false")));

        Assert.Contains(failures, f => f.Contains("Llm:DefaultProvider (fake) must be an enabled provider", StringComparison.Ordinal));
    }

    [Fact]
    public void FR158_Catalog_ids_must_be_unique_per_provider()
    {
        var failures = Failures(With(("Llm:Providers:Anthropic:Catalog:1:Id", "Claude-Opus-5-5")));

        Assert.Contains(failures, f => f.Contains("Llm:Providers:Anthropic:Catalog lists the model id", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public void FR160_Catalog_MaxOutputTokens_must_be_at_least_1(string value)
    {
        var failures = Failures(With(("Llm:Providers:Anthropic:Catalog:1:MaxOutputTokens", value)));

        Assert.Contains("Llm:Providers:Anthropic:Catalog:1:MaxOutputTokens must be at least 1.", failures);
    }

    [Fact]
    public void FR160_The_ceiling_must_be_at_least_1_when_set() =>
        Assert.Contains("Llm:MaxOutputTokensCeiling must be at least 1 when set.", Failures(With(("Llm:MaxOutputTokensCeiling", "0"))));

    [Fact]
    public void FR161_The_request_timeout_defaults_to_30_minutes_and_the_stream_idle_timeout_to_2_minutes()
    {
        using var services = Services(Base());

        var options = services.GetRequiredService<IOptions<LlmOptions>>().Value;

        Assert.Equal((TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(2)), (options.RequestTimeout, options.StreamIdleTimeout));
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:01")]
    public void FR161_The_stream_idle_timeout_must_be_positive(string value) =>
        Assert.Contains("Llm:StreamIdleTimeout must be positive.", Failures(With(("Llm:StreamIdleTimeout", value))));

    [Fact]
    public void FR161_The_LLM_HttpClients_have_no_client_timeout_so_long_streams_are_not_cut()
    {
        using var services = Services(Base());
        var factory = services.GetRequiredService<IHttpClientFactory>();

        using var modelInfo = factory.CreateClient(IAnthropicModelInfo.HttpClientName);
        using var anthropic = factory.CreateClient(nameof(Tevrin.Engine.Runtime.Llm.AnthropicLlmProvider));

        Assert.Equal(Timeout.InfiniteTimeSpan, modelInfo.Timeout);
        Assert.Equal(Timeout.InfiniteTimeSpan, anthropic.Timeout);
    }

    // ------------------------------------------------------------------ catalog (FR-157, FR-158)

    [Fact]
    public void FR157_FR598_without_Ollama_and_Fake_only_the_hosted_providers_are_listed()
    {
        using var services = Services(With(("Llm:Providers:Ollama:Enabled", "false"), ("Llm:Providers:Fake:Enabled", "false")));
        var catalog = services.GetRequiredService<ILlmProviderCatalog>();

        // FR-598: the new hosted providers are on unless turned off (Llm:Providers:{Gemini,Xai,Mistral,OpenRouter}:Enabled).
        Assert.Equal([LlmProvider.Anthropic, LlmProvider.Openai, LlmProvider.Gemini, LlmProvider.Xai, LlmProvider.Mistral, LlmProvider.Openrouter], catalog.EnabledProviders);
        Assert.Null(catalog.Availability(LlmProvider.Fake, 0));
        Assert.Equal(new LlmProviderAvailability(false, LlmProviderReason.NeedsConnection), catalog.Availability(LlmProvider.Anthropic, 0));
        Assert.Equal(Tevrin.Domain.Common.ErrorCodes.LlmProviderUnavailable, catalog.DefaultForNewProject([]).Error?.Code);
        Assert.Equal(LlmProvider.Anthropic, catalog.DefaultForNewProject([LlmProvider.Anthropic]).Value);
    }

    [Fact]
    public void FR602_The_catalog_is_the_model_catalog_then_operator_additions_whose_names_default_to_the_id()
    {
        using var services = Services(With(("Llm:Providers:Anthropic:Catalog:2:Id", "claude-custom-1"), ("Llm:Providers:Anthropic:Catalog:2:MaxOutputTokens", "8000"), ("Llm:Providers:Anthropic:Catalog:2:ContextTokens", "100000")));
        var catalog = services.GetRequiredService<ILlmProviderCatalog>();

        var anthropic = catalog.Catalog(LlmProvider.Anthropic);

        Assert.Equal(
            [.. Tevrin.Engine.Domain.Llm.ModelCatalog.For(LlmProvider.Anthropic).Select(m => m.Id), "claude-custom-1"],
            anthropic.Select(m => m.Id));
        Assert.Equal(new Tevrin.Engine.Domain.Agents.LlmCatalogModel("claude-opus-5-5", "Claude Opus 5.5", 128_000, 1_000_000, true), anthropic[0]);
        Assert.Equal(new Tevrin.Engine.Domain.Agents.LlmCatalogModel("claude-custom-1", "claude-custom-1", 8_000, 100_000, false), anthropic[^1]);

        // A model whose output limit isn't stated gets Llm:MaxOutputTokens.
        Assert.Equal(16_000, Assert.Single(catalog.Catalog(LlmProvider.Mistral)).MaxOutputTokens);
    }

    [Fact]
    public void FR602_Defaults_and_prices_come_from_the_model_catalog()
    {
        using var services = Services(Base());
        var catalog = services.GetRequiredService<ILlmProviderCatalog>();

        Assert.Equal(("gemini-4-carbon", "grok-4.7", "mistral-large-4-0", string.Empty), (catalog.DefaultModel(LlmProvider.Gemini), catalog.DefaultModel(LlmProvider.Xai), catalog.DefaultModel(LlmProvider.Mistral), catalog.DefaultModel(LlmProvider.Openrouter)));
        Assert.Equal("claude-opus-5-5", catalog.DefaultModel(LlmProvider.Anthropic));
        Assert.Equal(new Tevrin.Engine.Domain.Agents.ModelPrice(2m, 10m), catalog.PriceOf("claude-sonnet-5-5"));
        Assert.Equal(new Tevrin.Engine.Domain.Agents.ModelPrice(0m, 0m), catalog.PriceOf("fake-1"));
        Assert.Null(catalog.PriceOf("not-a-catalog-model"));
    }

    [Fact]
    public void FR605_The_rate_of_a_run_is_free_locally_else_the_catalog_price_on_its_date_else_the_configured_one_else_unknown()
    {
        using var services = Services(With(("Llm:Pricing:my-model:InputPerMTok", "3"), ("Llm:Pricing:my-model:OutputPerMTok", "9")));
        var catalog = services.GetRequiredService<ILlmProviderCatalog>();

        Assert.Equal(1.50m, catalog.RateOn(LlmProvider.Gemini, "gemini-3.8-flash", new DateOnly(2027, 1, 1))!.Input);
        Assert.Equal(0.75m, catalog.RateOn(LlmProvider.Gemini, "gemini-3.8-flash", new DateOnly(2026, 12, 31))!.Input);
        Assert.Equal(new Tevrin.Engine.Domain.Llm.ModelRate(null, 3m, 3m, 9m), catalog.RateOn(LlmProvider.Anthropic, "my-model", new DateOnly(2027, 1, 1)));
        Assert.Null(catalog.RateOn(LlmProvider.Anthropic, "not-a-catalog-model", new DateOnly(2027, 1, 1)));

        // An OpenRouter model has no catalog price (its answers report their cost); every local model costs nothing.
        Assert.Null(catalog.RateOn(LlmProvider.Openrouter, "z-ai/glm-5", new DateOnly(2027, 1, 1)));
        Assert.Equal(Tevrin.Engine.Domain.Llm.ModelRate.Free, catalog.RateOn(LlmProvider.Ollama, "llama3.3:70b", new DateOnly(2027, 1, 1)));
        Assert.Equal(Tevrin.Engine.Domain.Llm.ModelRate.Free, catalog.RateOn(LlmProvider.Fake, "fake-2", new DateOnly(2027, 1, 1)));
    }

    [Fact]
    public void FR274_Models_per_agent_still_bind_by_the_0_6_1_enum_member_names()
    {
        // appsettings.json, Railway and secrets.env.example name agents by the 0.6.1 AgentKind member (PascalCase,
        // e.g. Llm__Providers__Anthropic__Models__StackAnalyst); the enum binding also took any case and the wire value.
        using var services = Services(With(
            ("Llm:Providers:Anthropic:Models:IdeaRefinement", "model-a"),
            ("Llm:Providers:Anthropic:Models:StackAnalyst", "model-b"),
            ("Llm:Providers:Anthropic:Models:codereview", "model-c"),
            ("Llm:Providers:Anthropic:Models:build_fix", "model-d")));

        var models = services.GetRequiredService<ILlmProviderCatalog>().DefaultAgentModels(LlmProvider.Anthropic);

        Assert.Equal(
            new Dictionary<string, string>
            {
                [SdlcAgents.IdeaRefinement] = "model-a",
                [SdlcAgents.StackAnalyst] = "model-b",
                [SdlcAgents.CodeReview] = "model-c",
                [SdlcAgents.BuildFix] = "model-d",
            },
            models);
    }

    [Fact]
    public void FR274_An_unknown_agent_name_still_fails_startup_and_lists_the_member_names()
    {
        var failures = Failures(With(("Llm:Providers:Anthropic:Models:Reviewer", "claude-opus-5-5")));

        Assert.Contains(
            "Llm:Providers:Anthropic:Models:Reviewer is not an agent (IdeaRefinement, SpecGenerator, PlanGenerator, CodeGenerator, CodeReview, RepositoryAnalyst, StackAnalyst, BuildFix).",
            failures);
    }

    [Theory]
    [InlineData("CodeReview", SdlcAgents.CodeReview)]
    [InlineData(" CodeReview ", SdlcAgents.CodeReview)]
    [InlineData("CODEREVIEW", SdlcAgents.CodeReview)]
    [InlineData("code_review", SdlcAgents.CodeReview)]
    [InlineData("RepositoryAnalyst", SdlcAgents.RepositoryAnalyst)]
    public void FR274_Agent_config_names_parse_as_before(string name, string expected)
    {
        Assert.True(SdlcAgents.TryParseConfigName(name, out var agent));
        Assert.Equal(expected, agent);
    }

    [Theory]
    [InlineData("Code_Review")]
    [InlineData("CODE_REVIEW")]
    [InlineData("4")]
    [InlineData("")]
    [InlineData(null)]
    public void FR274_Names_the_enum_binding_rejected_are_still_rejected(string? name) =>
        Assert.False(SdlcAgents.TryParseConfigName(name, out _));

    // ------------------------------------------------------------------ output limit resolver (FR-160)

    [Fact]
    public async Task FR160_A_listed_model_uses_the_catalog_without_a_lookup()
    {
        var anthropic = new FakeAnthropicModelInfo(96_000);
        await using var services = Services(Base(), anthropic);
        await using var scope = services.CreateAsyncScope();

        var limit = await scope.ServiceProvider.GetRequiredService<ILlmOutputLimits>().ResolveAsync(LlmProvider.Anthropic, "claude-opus-5-5", "sk-key", TestContext.Current.CancellationToken);

        Assert.Equal((128_000, 0), (limit, anthropic.Calls));
    }

    [Fact]
    public async Task FR160_An_unlisted_Anthropic_model_uses_the_discovered_limit_capped_by_the_ceiling()
    {
        var anthropic = new FakeAnthropicModelInfo(96_000);
        await using var services = Services(With(("Llm:MaxOutputTokensCeiling", "50000")), anthropic);
        await using var scope = services.CreateAsyncScope();

        var limit = await scope.ServiceProvider.GetRequiredService<ILlmOutputLimits>().ResolveAsync(LlmProvider.Anthropic, "claude-new-x", "sk-key", TestContext.Current.CancellationToken);

        Assert.Equal((50_000, 1), (limit, anthropic.Calls));
    }

    [Fact]
    public async Task FR160_Without_a_key_no_lookup_is_made_and_the_fallback_applies()
    {
        var anthropic = new FakeAnthropicModelInfo(96_000);
        await using var services = Services(With(("Llm:MaxOutputTokens", "12000")), anthropic);
        await using var scope = services.CreateAsyncScope();

        var limit = await scope.ServiceProvider.GetRequiredService<ILlmOutputLimits>().ResolveAsync(LlmProvider.Anthropic, "claude-new-x", apiKey: null, TestContext.Current.CancellationToken);

        Assert.Equal((12_000, 0), (limit, anthropic.Calls));
    }

    [Fact]
    public async Task FR160_FR602_A_Gemini_model_uses_the_models_lists_output_limit_kept_24_hours()
    {
        var lister = new FakeModelLister([new("gemini-4-carbon", MaxOutputTokens: 65_536), new("gemini-4-neon")]);
        await using var services = Services(Base(), lister: lister);
        var ct = TestContext.Current.CancellationToken;

        int[] limits = new int[3];
        for (var i = 0; i < 2; i++)
        {
            await using var scope = services.CreateAsyncScope();
            limits[i] = await scope.ServiceProvider.GetRequiredService<ILlmOutputLimits>().ResolveAsync(LlmProvider.Gemini, "gemini-4-carbon", "AIza-key", ct);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            limits[2] = await scope.ServiceProvider.GetRequiredService<ILlmOutputLimits>().ResolveAsync(LlmProvider.Gemini, "gemini-4-neon", "AIza-key", ct);
        }

        // The listed limit, kept (one listing for carbon); neon has none listed, so the fallback applies.
        Assert.Equal((65_536, 65_536, 16_000, 2), (limits[0], limits[1], limits[2], lister.Calls));
    }

    [Fact]
    public async Task FR160_FR602_A_failed_OpenRouter_listing_falls_back_and_xAI_is_never_listed()
    {
        var lister = new FakeModelLister(null);
        await using var services = Services(With(("Llm:MaxOutputTokens", "12000")), lister: lister);
        await using var scope = services.CreateAsyncScope();
        var limits = scope.ServiceProvider.GetRequiredService<ILlmOutputLimits>();

        var openRouter = await limits.ResolveAsync(LlmProvider.Openrouter, "z-ai/glm-5", "sk-or-key", TestContext.Current.CancellationToken);
        var xai = await limits.ResolveAsync(LlmProvider.Xai, "grok-4.7", "xai-key", TestContext.Current.CancellationToken);

        Assert.Equal((12_000, 12_000, 1), (openRouter, xai, lister.Calls));
    }

    private sealed class FakeModelLister(Tevrin.Engine.Domain.Llm.ProviderListedModel[]? models) : ILlmModelLister
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<Tevrin.Engine.Domain.Llm.ProviderListedModel>> ListAsync(LlmProvider provider, string apiKey, CancellationToken cancellationToken)
        {
            Calls++;
            return models is null
                ? Task.FromException<IReadOnlyList<Tevrin.Engine.Domain.Llm.ProviderListedModel>>(new LlmProviderException("unavailable", transient: true, 503))
                : Task.FromResult<IReadOnlyList<Tevrin.Engine.Domain.Llm.ProviderListedModel>>(models);
        }
    }

    private sealed class FakeAnthropicModelInfo(int? maxTokens) : IAnthropicModelInfo
    {
        public int Calls { get; private set; }

        public Task<int?> MaxOutputTokensAsync(string model, string apiKey, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(maxTokens);
        }
    }
}
