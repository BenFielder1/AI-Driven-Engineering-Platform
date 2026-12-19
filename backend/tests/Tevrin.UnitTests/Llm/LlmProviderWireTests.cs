using System.Text.Json;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>FR-599–FR-601, FR-603: what each hosted adapter's requests must and mustn't carry, on recorded responses.</summary>
public sealed class LlmProviderWireTests
{
    private const string Key = LlmProviderProfiles.ApiKey;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static LlmRequest Request(string model, string? cacheKey = null, IReadOnlyList<string>? systemParts = null) => new()
    {
        Model = model,
        System = systemParts is null ? "You are a test." : string.Concat(systemParts),
        SystemParts = systemParts,
        Messages = [new LlmMessage(LlmRole.User, "Hello")],
        MaxTokens = 4096,
        ApiKey = Key,
        CacheKey = cacheKey,
    };

    private static async Task<JsonElement> SendAsync(string dir, LlmRequest request)
    {
        var profile = LlmProviderProfiles.Get(dir);
        var handler = new RecordedHandler().Then(LlmProviderProfiles.Recorded(dir, "text.sse"));
        await profile.Create(new HttpClient(handler), LlmProviderProfiles.Options()).CompleteAsync(request, Ct);
        return Assert.Single(handler.Requests).Json;
    }

    [Fact]
    public async Task FR599_OpenAI_uses_the_Responses_API_unstored_with_encrypted_reasoning_and_a_developer_message()
    {
        var body = await SendAsync("openai", Request("gpt-6.2-sol"));

        Assert.False(body.GetProperty("store").GetBoolean());
        Assert.True(body.GetProperty("stream").GetBoolean());
        Assert.Equal(["reasoning.encrypted_content"], body.GetProperty("include").EnumerateArray().Select(i => i.GetString()));
        Assert.Equal(4096, body.GetProperty("max_output_tokens").GetInt32());
        var input = body.GetProperty("input").EnumerateArray().ToList();
        Assert.Equal(("developer", "You are a test."), (input[0].GetProperty("role").GetString(), input[0].GetProperty("content").GetString()));
        Assert.False(body.TryGetProperty("instructions", out _));
        Assert.False(body.TryGetProperty("prompt_cache_key", out _));
        Assert.Equal("30m", body.GetProperty("prompt_cache_options").GetProperty("ttl").GetString());
        Assert.False(body.TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task FR599_FR601_OpenAI_and_xAI_send_a_stable_cache_key_when_one_is_set()
    {
        var openAi = await SendAsync("openai", Request("gpt-6.2-sol", cacheKey: "project-agent-hash"));
        var xai = await SendAsync("xai", Request("grok-4.7", cacheKey: "project-agent-hash"));

        Assert.Equal(("project-agent-hash", "30m"), (openAi.GetProperty("prompt_cache_key").GetString(), openAi.GetProperty("prompt_cache_options").GetProperty("ttl").GetString()));
        Assert.Equal("project-agent-hash", xai.GetProperty("prompt_cache_key").GetString());
        Assert.False(xai.TryGetProperty("prompt_cache_options", out _));
        Assert.False(xai.GetProperty("store").GetBoolean());
        Assert.Equal("system", xai.GetProperty("input")[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task FR600_Gemini_sends_the_key_only_in_the_x_goog_api_key_header()
    {
        var profile = LlmProviderProfiles.Get("gemini");
        var handler = new RecordedHandler()
            .Then(LlmProviderProfiles.Recorded("gemini", "text.sse"))
            .Then(LlmProviderProfiles.Recorded("gemini", "models.json"))
            .Then("""{"models":[]}""");
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        await provider.CompleteAsync(Request("gemini-4-carbon"), Ct);
        await provider.ListModelsAsync(Key, Ct);
        await provider.CheckKeyAsync(Key, Ct);

        Assert.Equal(3, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.DoesNotContain(Key, r.Uri, StringComparison.Ordinal);
            Assert.DoesNotContain("key=", r.Uri, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(Key, r.Headers["x-goog-api-key"]);
            Assert.False(r.Headers.ContainsKey("Authorization"));
        });
    }

    [Fact]
    public async Task FR600_Gemini_request_shape_has_system_instruction_and_output_limit()
    {
        var body = await SendAsync("gemini", Request("gemini-4-carbon"));

        Assert.Equal("You are a test.", body.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal(4096, body.GetProperty("generationConfig").GetProperty("maxOutputTokens").GetInt32());
        var content = Assert.Single(body.GetProperty("contents").EnumerateArray());
        Assert.Equal(("user", "Hello"), (content.GetProperty("role").GetString(), content.GetProperty("parts")[0].GetProperty("text").GetString()));
    }

    [Fact]
    public async Task FR598_FR600_a_Gemini_turn_restored_without_its_parts_gets_the_placeholder_signature()
    {
        var handler = new RecordedHandler().Then(LlmProviderProfiles.Recorded("gemini", "final.sse"));
        var provider = new GeminiLlmProvider(new HttpClient(handler), LlmProviderProfiles.Options());
        var call = new LlmToolCall("call_1_1", "list_files", """{"path":"."}""");

        await provider.CompleteTurnAsync(
            new LlmToolRequest
            {
                Request = Request("gemini-4-carbon"),
                Tools = new ListFilesTool().Definitions,
                Exchanges = [new LlmToolExchange(string.Empty, [call], [new LlmToolResult("call_1_1", "README.md", false)])],
            },
            Ct);

        var contents = Assert.Single(handler.Requests).Json.GetProperty("contents");
        var part = contents[1].GetProperty("parts")[0];
        Assert.Equal(GeminiLlmProvider.SkipThoughtSignature, part.GetProperty("thoughtSignature").GetString());
        Assert.False(part.GetProperty("functionCall").TryGetProperty("id", out _));
        Assert.False(contents[2].GetProperty("parts")[0].GetProperty("functionResponse").TryGetProperty("id", out _));
    }

    [Fact]
    public async Task FR600_a_Gemini_safety_stop_with_no_text_is_a_permanent_failure()
    {
        var handler = new RecordedHandler().Then("""
            data: {"candidates":[{"content":{"parts":[],"role":"model"},"finishReason":"SAFETY","index":0}],"usageMetadata":{"promptTokenCount":12,"totalTokenCount":12}}

            """);
        var ex = await Assert.ThrowsAsync<LlmProviderException>(() => new GeminiLlmProvider(new HttpClient(handler), LlmProviderProfiles.Options()).CompleteAsync(Request("gemini-4-carbon"), Ct));

        Assert.False(ex.Transient);
        Assert.Contains("safety", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR601_OpenRouter_asks_only_for_endpoints_that_support_every_parameter()
    {
        var openRouter = await SendAsync("openrouter", Request("z-ai/glm-5"));
        var mistral = await SendAsync("mistral", Request("mistral-large-4-0"));

        Assert.True(openRouter.GetProperty("provider").GetProperty("require_parameters").GetBoolean());
        Assert.False(mistral.TryGetProperty("provider", out _));
        foreach (var body in new[] { openRouter, mistral })
        {
            Assert.Equal(4096, body.GetProperty("max_tokens").GetInt32());
            Assert.False(body.TryGetProperty("stream_options", out _));
            Assert.Equal("system", body.GetProperty("messages")[0].GetProperty("role").GetString());
        }
    }

    [Fact]
    public async Task FR605_OpenRouter_asks_for_usage_accounting_and_each_answers_cost_prices_the_run()
    {
        var openRouter = await SendAsync("openrouter", Request("z-ai/glm-5"));
        var mistral = await SendAsync("mistral", Request("mistral-large-4-0"));

        Assert.True(openRouter.GetProperty("usage").GetProperty("include").GetBoolean());
        Assert.False(mistral.TryGetProperty("usage", out _));

        // Through the run's meter: each answer's usage.cost (0.000294 + 0.00013), with no catalog price for the model.
        var handler = new RecordedHandler()
            .Then(LlmProviderProfiles.Recorded("openrouter", "tool-call.sse"))
            .Then(LlmProviderProfiles.Recorded("openrouter", "final.sse"));
        var meter = new LlmUsageMeter(new OpenRouterLlmProvider(new HttpClient(handler), LlmProviderProfiles.Options()));
        await LlmToolLoop.RunAsync(meter, Request("z-ai/glm-5"), new ListFilesTool(), Ct);

        Assert.Equal([0.000294m, 0.00013m], meter.Requests.Select(r => r.ProviderCost));
        Assert.Equal(0.0004m, Tevrin.Engine.Domain.Llm.UsageCost.Of(meter.Requests, rate: null));
    }

    [Fact]
    public async Task FR603_OpenRouter_prices_per_token_become_prices_per_million()
    {
        var handler = new RecordedHandler().Then(LlmProviderProfiles.Recorded("openrouter", "models.json"));

        var models = await new OpenRouterLlmProvider(new HttpClient(handler), LlmProviderProfiles.Options()).ListModelsAsync(Key, Ct);

        var glm = models[0];
        Assert.Equal(("Z.ai: GLM 5", 200_000, 128_000), (glm.Name, glm.ContextTokens, glm.MaxOutputTokens));
        Assert.Equal((0.6m, 0.11m, 2.2m, (decimal?)null), (glm.Price!.Input, glm.Price.CachedInput, glm.Price.Output, glm.Price.CacheWrite));
        Assert.Equal(5m, models[1].Price!.CacheWrite);
        Assert.Equal((0m, 0m, (int?)null), (models[2].Price!.Input, models[2].Price!.Output, models[2].MaxOutputTokens));
    }

    [Fact]
    public async Task FR603_Gemini_lists_only_models_that_generate_content_without_the_models_prefix()
    {
        var handler = new RecordedHandler().Then(LlmProviderProfiles.Recorded("gemini", "models.json"));

        var models = await new GeminiLlmProvider(new HttpClient(handler), LlmProviderProfiles.Options()).ListModelsAsync(Key, Ct);

        Assert.Equal(("gemini-4-carbon", 1_048_576, 65_536), (models[0].Id, models[0].ContextTokens, models[0].MaxOutputTokens));
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000", Assert.Single(handler.Requests).Uri);
    }

    [Fact]
    public async Task FR604_Anthropic_system_parts_are_blocks_with_cache_markers()
    {
        var body = await SendAsync("anthropic", Request("claude-opus-5-5", systemParts: ["Role and rules. ", "Project material. ", "This step."]));

        var blocks = body.GetProperty("system").EnumerateArray().ToList();
        Assert.Equal(["Role and rules. ", "Project material. ", "This step."], blocks.Select(b => b.GetProperty("text").GetString()));
        Assert.All(blocks, b => Assert.Equal("ephemeral", b.GetProperty("cache_control").GetProperty("type").GetString()));
    }

    [Fact]
    public async Task FR598_Anthropic_without_system_parts_sends_one_system_string()
    {
        var body = await SendAsync("anthropic", Request("claude-opus-5-5"));

        Assert.Equal("You are a test.", body.GetProperty("system").GetString());
    }
}
