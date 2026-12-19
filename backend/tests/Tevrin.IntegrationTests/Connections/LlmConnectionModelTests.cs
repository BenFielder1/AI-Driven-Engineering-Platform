using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Tevrin.Api.Features.Connections;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Llm;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Connections;

/// <summary>FR-603: GET /api/me/connections/llm/{id}/models, with the providers' models endpoints stubbed (rule 10).</summary>
[Collection(ApiTestGroup.Name)]
public sealed class LlmConnectionModelTests(TevrinApiFactory factory) : IDisposable
{
    private const string AnthropicKey = "sk-ant-api03-modelListSecretKey-e5f6";
    private const string OpenRouterKey = "sk-or-v1-modelListSecretKey-g7h8";

    private const string AnthropicModels = """
        {"data":[
          {"type":"model","id":"claude-sonnet-5-5","display_name":"Claude Sonnet 5.5","max_input_tokens":1000000,"max_tokens":128000},
          {"type":"model","id":"claude-preview-6","display_name":"Claude Preview 6"},
          {"type":"model","id":"claude-opus-5-5","display_name":"Claude Opus 5.5","max_input_tokens":1000000,"max_tokens":64000}],
         "has_more":false,"last_id":"claude-opus-5-5"}
        """;

    private readonly LlmStubHandler _anthropic = new();
    private readonly LlmStubHandler _openai = new();
    private readonly LlmStubHandler _openrouter = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR603_lists_catalog_models_first_then_the_others_by_id_with_prices_and_without_the_key()
    {
        var app = App();
        using var user = await ApiSession.RegisterAsync(app);
        var connection = await LlmStubs.CreateAsync(user.Client, "anthropic", AnthropicKey);
        _anthropic.Enqueue(HttpStatusCode.OK, AnthropicModels);

        var response = await GetAsync(user, connection.Id);
        var text = await response.Content.ReadAsStringAsync(Ct);
        var models = await ProjectApi.ReadAsync<LlmConnectionModelsDto>(response);

        Assert.Equal((connection.Id, LlmProvider.Anthropic, ModelCatalog.CheckedOn), (models.ConnectionId, models.Provider, models.CatalogCheckedOn));
        Assert.Equal(["claude-opus-5-5", "claude-sonnet-5-5", "claude-preview-6"], models.Models.Select(m => m.Id));
        var opus = models.Models[0];
        Assert.Equal(("Claude Opus 5.5", true, true, true, 64_000, 1_000_000), (opus.Name, opus.InCatalog, opus.Recommended, opus.InPicker, opus.MaxOutputTokens, opus.ContextTokens));
        Assert.Equal((4m, 0.20m, 20m, (decimal?)5m), (opus.Price!.Input, opus.Price.CachedInput, opus.Price.Output, opus.Price.CacheWrite));
        Assert.Equal(new DateOnly(2027, 9, 22), opus.RetiresOn);
        var preview = models.Models[2];
        Assert.Equal(("Claude Preview 6", false, false, true), (preview.Name, preview.InCatalog, preview.Recommended, preview.InPicker));
        Assert.Null(preview.Price); // FR-602: cost unknown, never 0
        Assert.Equal((HttpMethod.Get, "https://llm-api.invalid/v1/models?limit=1000", AnthropicKey), (_anthropic.Requests[^1].Method, _anthropic.Requests[^1].Uri, _anthropic.Requests[^1].Headers["x-api-key"]));
        Assert.DoesNotContain(AnthropicKey, text, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.Logs.Entries, e => e.ToString().Contains(AnthropicKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR603_the_list_is_kept_for_an_hour_per_connection()
    {
        var app = App();
        using var user = await ApiSession.RegisterAsync(app);
        var first = await LlmStubs.CreateAsync(user.Client, "anthropic", AnthropicKey, "One");
        var second = await LlmStubs.CreateAsync(user.Client, "anthropic", AnthropicKey, "Two");
        var before = _anthropic.Requests.Count;
        _anthropic.Enqueue(HttpStatusCode.OK, AnthropicModels);
        _anthropic.Enqueue(HttpStatusCode.OK, AnthropicModels);

        var a = await ProjectApi.ReadAsync<LlmConnectionModelsDto>(await GetAsync(user, first.Id));
        var again = await ProjectApi.ReadAsync<LlmConnectionModelsDto>(await GetAsync(user, first.Id));
        await ProjectApi.ReadAsync<LlmConnectionModelsDto>(await GetAsync(user, second.Id));

        Assert.Equal(before + 2, _anthropic.Requests.Count);
        Assert.Equal(a.FetchedAt, again.FetchedAt);
        Assert.Equal(a.Models.Select(m => m.Id), again.Models.Select(m => m.Id));
    }

    [Fact]
    public async Task FR603_a_key_the_provider_rejects_is_CREDENTIAL_INVALID_409()
    {
        var app = App();
        using var user = await ApiSession.RegisterAsync(app);
        var connection = await LlmStubs.CreateAsync(user.Client, "anthropic", AnthropicKey);
        _anthropic.Enqueue(HttpStatusCode.Unauthorized, """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""");

        var problem = await Problems.AssertAsync(await GetAsync(user, connection.Id), HttpStatusCode.Conflict, ErrorCodes.CredentialInvalid);

        Assert.DoesNotContain(AnthropicKey, problem.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task FR603_a_provider_that_fails_is_LLM_PROVIDER_UNAVAILABLE_503_and_nothing_is_kept(HttpStatusCode status)
    {
        var app = App();
        using var user = await ApiSession.RegisterAsync(app);
        var connection = await LlmStubs.CreateAsync(user.Client, "anthropic", AnthropicKey);
        _anthropic.Enqueue(status, """{"type":"error","error":{"type":"api_error","message":"busy"}}""");

        await Problems.AssertAsync(await GetAsync(user, connection.Id), HttpStatusCode.ServiceUnavailable, ErrorCodes.LlmProviderUnavailable);

        _anthropic.Enqueue(HttpStatusCode.OK, AnthropicModels);
        var models = await ProjectApi.ReadAsync<LlmConnectionModelsDto>(await GetAsync(user, connection.Id));
        Assert.Equal(3, models.Models.Count);
    }

    [Fact]
    public async Task FR157_FR603_a_turned_off_provider_is_LLM_PROVIDER_UNAVAILABLE_503_and_not_called()
    {
        using var enabled = await ApiSession.RegisterAsync(App());
        var connection = await LlmStubs.CreateAsync(enabled.Client, "anthropic", AnthropicKey);
        var disabled = App(("Llm:Providers:Anthropic:Enabled", "false"));
        using var user = await ApiSession.LoginAsync(disabled, enabled.User!.Email);
        var before = _anthropic.Requests.Count;

        await Problems.AssertAsync(await GetAsync(user, connection.Id), HttpStatusCode.ServiceUnavailable, ErrorCodes.LlmProviderUnavailable);

        Assert.Equal(before, _anthropic.Requests.Count);
    }

    [Fact]
    public async Task FR603_another_users_connection_is_404_and_anonymous_callers_are_401()
    {
        var app = App();
        using var owner = await ApiSession.RegisterAsync(app);
        using var other = await ApiSession.RegisterAsync(app);
        var connection = await LlmStubs.CreateAsync(owner.Client, "anthropic", AnthropicKey);
        var before = _anthropic.Requests.Count;
        using var anonymous = factory.CreateClient();

        await Problems.AssertAsync(await GetAsync(other, connection.Id), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await GetAsync(other, Guid.CreateVersion7()), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await anonymous.GetAsync(new Uri($"/api/me/connections/llm/{connection.Id}/models", UriKind.Relative), Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);

        Assert.Equal(before, _anthropic.Requests.Count);
    }

    [Fact]
    public async Task FR601_FR603_an_OpenRouter_connection_lists_its_models_with_per_million_prices()
    {
        // Needs the ck_llm_credentials_provider constraint to allow the M124 providers (data engineer's migration).
        var app = App();
        using var user = await ApiSession.RegisterAsync(app);
        var connection = await LlmStubs.CreateAsync(user.Client, "openrouter", OpenRouterKey);
        _openrouter.Enqueue(HttpStatusCode.OK, """
            {"data":[
              {"id":"z-ai/glm-5","name":"Z.ai: GLM 5","context_length":200000,"top_provider":{"max_completion_tokens":128000},
               "pricing":{"prompt":"0.0000006","completion":"0.0000022","input_cache_read":"0.00000011"},"supported_parameters":["tools","max_tokens"]},
              {"id":"acme/model-x","name":"Acme X","context_length":32000,"pricing":{"prompt":"0","completion":"0"},"supported_parameters":["tools"]},
              {"id":"acme/no-tools","name":"Acme No Tools","context_length":32000,"pricing":{"prompt":"0","completion":"0"},"supported_parameters":["max_tokens"]}]}
            """);

        var models = await ProjectApi.ReadAsync<LlmConnectionModelsDto>(await GetAsync(user, connection.Id));

        Assert.Equal(LlmProvider.Openrouter, models.Provider);
        Assert.Equal(["acme/model-x", "z-ai/glm-5"], models.Models.Select(m => m.Id));
        var glm = models.Models[1];
        Assert.Equal((false, 200_000, 128_000), (glm.InCatalog, glm.ContextTokens, glm.MaxOutputTokens));
        Assert.Equal((0.6m, 0.11m, 2.2m), (glm.Price!.Input, glm.Price.CachedInput, glm.Price.Output));
        Assert.Equal($"Bearer {OpenRouterKey}", _openrouter.Requests[^1].Headers["Authorization"]);
    }

    public void Dispose()
    {
        _anthropic.Dispose();
        _openai.Dispose();
        _openrouter.Dispose();
    }

    private WebApplicationFactory<Program> App(params (string Key, string Value)[] settings) =>
        LlmStubs.App(
            factory,
            new Dictionary<LlmProvider, LlmStubHandler> { [LlmProvider.Anthropic] = _anthropic, [LlmProvider.Openai] = _openai, [LlmProvider.Openrouter] = _openrouter },
            settings);

    private static Task<HttpResponseMessage> GetAsync(ApiSession session, Guid id) =>
        session.Client.GetAsync(new Uri($"/api/me/connections/llm/{id}/models", UriKind.Relative), Ct);
}
