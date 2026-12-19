using System.Net;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>
/// FR-598–FR-601 acceptance: one contract suite run against every hosted adapter (Anthropic, OpenAI, Gemini, xAI, Mistral,
/// OpenRouter) on recorded responses (<see cref="LlmProviderProfiles"/>): each streams text, completes a two-call tool
/// loop (sending the provider's reasoning items back unchanged), forces a final answer, reports cached tokens, maps 401,
/// 429 and 5xx to the existing failures, honours cancellation, lists the models a key can use and checks a key at its
/// fixed address. No test calls a real API.
/// </summary>
public sealed class LlmProviderContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Providers => LlmProviderProfiles.Names;

    public static TheoryData<string, int> ProviderStatuses
    {
        get
        {
            var data = new TheoryData<string, int>();
            foreach (var profile in LlmProviderProfiles.All)
            {
                foreach (var status in new[] { 401, 429, 500, 503 })
                {
                    data.Add(profile.Dir, status);
                }
            }

            return data;
        }
    }

    private const string Key = LlmProviderProfiles.ApiKey;

    private static LlmRequest Request(LlmProviderProfile profile) => new()
    {
        Model = profile.Model,
        System = "You are a test.",
        Messages = [new LlmMessage(LlmRole.User, "Hello")],
        MaxTokens = 4096,
        ApiKey = Key,
    };

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR598_streams_text_and_reports_usage_with_cached_tokens(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler().Then(LlmProviderProfiles.Recorded(name, "text.sse"));
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        var completion = await provider.CompleteAsync(Request(profile), Ct);

        Assert.Equal(("Hello there", 120, 100, 7), (completion.Text, completion.InputTokens, completion.CachedInputTokens, completion.OutputTokens));
        Assert.False(LlmToolLoop.IsLengthStop(completion.StopReason));
        var sent = Assert.Single(handler.Requests);
        Assert.Equal((HttpMethod.Post, profile.CompletionUrl), (sent.Method, sent.Uri));
        Assert.DoesNotContain(Key, sent.Uri, StringComparison.Ordinal);
        Assert.Contains(sent.Headers.Values, v => v.Contains(Key, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR598_completes_a_two_call_tool_loop_sending_the_providers_items_back_unchanged(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler()
            .Then(LlmProviderProfiles.Recorded(name, "tool-call.sse"))
            .Then(LlmProviderProfiles.Recorded(name, "final.sse"));
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());
        var tools = new ListFilesTool();

        var result = await LlmToolLoop.RunAsync(provider, Request(profile), tools, Ct);

        Assert.Equal(("Done.", 2), (result.Completion.Text, result.Turns));
        Assert.Equal((460, 200, profile.LoopCacheWriteTokens, 16), (result.Completion.InputTokens, result.Completion.CachedInputTokens, result.Completion.CacheWriteTokens, result.Completion.OutputTokens));
        var call = Assert.Single(tools.Calls);
        Assert.Equal((profile.CallId, "list_files", "."), (call.Id, call.Name, System.Text.Json.JsonDocument.Parse(call.ArgumentsJson).RootElement.GetProperty("path").GetString()));
        Assert.Equal(2, handler.Requests.Count);
        profile.AssertReplay(handler.Requests[1].Json);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR598_forces_a_final_answer_without_tool_calls(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler().Then(LlmProviderProfiles.Recorded(name, "final.sse"));
        var provider = (IToolCallingLlmProvider)profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        var turn = await provider.CompleteTurnAsync(
            new LlmToolRequest { Request = Request(profile), Tools = new ListFilesTool().Definitions, ForceFinalAnswer = true },
            Ct);

        Assert.Equal(("Done.", 0), (turn.Text, turn.Calls.Count));
        profile.AssertForced(Assert.Single(handler.Requests).Json);
    }

    [Theory]
    [MemberData(nameof(ProviderStatuses))]
    public async Task FR598_maps_401_429_and_5xx_to_the_existing_failures(string name, int status)
    {
        var profile = LlmProviderProfiles.Get(name);
        var sentStatus = status == 401 ? profile.RejectedStatus : status;
        var handler = new RecordedHandler().Then(LlmProviderProfiles.ErrorBody(name, status), (HttpStatusCode)sentStatus);
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        var ex = await Assert.ThrowsAsync<LlmProviderException>(() => provider.CompleteAsync(Request(profile), Ct));

        Assert.Equal(EngineErrorCodes.ProviderError, ex.ErrorCode);
        Assert.Equal((status != 401, (int?)status), (ex.Transient, ex.StatusCode));
        Assert.DoesNotContain(Key, ex.Message, StringComparison.Ordinal);
        if (status == 401)
        {
            // NFR-SEC: a rejected key gets a fixed message, never the provider's echo of it.
            Assert.EndsWith("rejected the API key (HTTP 401).", ex.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR598_cancelling_the_call_aborts_the_stream(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var provider = profile.Create(new HttpClient(new RecordedHandler { Stall = true }), LlmProviderProfiles.Options());
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(150));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.CompleteAsync(Request(profile), cancel.Token));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR603_lists_the_chat_models_with_tools_the_key_can_use(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler().Then(LlmProviderProfiles.Recorded(name, "models.json"));
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        var models = await provider.ListModelsAsync(Key, Ct);

        Assert.Equal(profile.ListedIds, models.Select(m => m.Id));
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.DoesNotContain(Key, sent.Uri, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR603_a_rejected_key_fails_the_models_list_with_status_401(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler().Then(LlmProviderProfiles.ErrorBody(name, 401), (HttpStatusCode)profile.RejectedStatus);
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        var ex = await Assert.ThrowsAsync<LlmProviderException>(() => provider.ListModelsAsync(Key, Ct));

        Assert.Equal((401, false), (ex.StatusCode, ex.Transient));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR78_FR601_keys_are_checked_at_the_providers_fixed_address(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var accepted = new RecordedHandler().Then("""{"data":[]}""");
        var rejected = new RecordedHandler().Then(LlmProviderProfiles.ErrorBody(name, 401), (HttpStatusCode)profile.RejectedStatus);

        var valid = await profile.Create(new HttpClient(accepted), LlmProviderProfiles.Options()).CheckKeyAsync(Key, Ct);
        var invalid = await profile.Create(new HttpClient(rejected), LlmProviderProfiles.Options()).CheckKeyAsync(Key, Ct);

        Assert.Equal((LlmKeyCheckOutcome.Valid, LlmKeyCheckOutcome.Rejected), (valid.Outcome, invalid.Outcome));
        var sent = Assert.Single(accepted.Requests);
        Assert.Equal((HttpMethod.Get, profile.KeyCheckUrl), (sent.Method, sent.Uri));
        Assert.DoesNotContain(Key, invalid.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR598_a_missing_key_is_never_sent(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler();
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        var ex = await Assert.ThrowsAsync<LlmProviderException>(() => provider.CompleteAsync(new LlmRequest
        {
            Model = profile.Model,
            System = "s",
            Messages = [new LlmMessage(LlmRole.User, "Hello")],
            ApiKey = " ",
        }, Ct));

        Assert.Equal(EngineErrorCodes.ProviderNotConfigured, ex.ErrorCode);
        Assert.Empty(handler.Requests);
    }
}
