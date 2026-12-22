using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>
/// FR-634: past 100,000 tokens, results older than the last 10 turns are replaced by a one-line note, in one batch, and the
/// boundary stays put until the trimmed conversation passes 100,000 again. Anthropic does it on its side (context editing).
/// Recorded responses only.
/// </summary>
public sealed class ToolResultTrimmingTests
{
    private const string Note = "[Result removed to save space:";

    private static readonly LlmToolLoopOptions Trimming = new() { MaxTurns = 60, Trim = new LlmTrimOptions() };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Providers => LlmProviderProfiles.Names;

    private static LlmRequest Request(string model = "m-1") => new()
    {
        Model = model,
        System = "You are a test.",
        Messages = [new LlmMessage(LlmRole.User, "go")],
        MaxTokens = 1000,
        ApiKey = LlmProviderProfiles.ApiKey,
    };

    /// <summary>The input tokens of turn <paramref name="turn"/>: 101,000 on turn 25, less after trimming, 100,001 on turn 40.</summary>
    private static int InputTokens(int turn) => turn switch
    {
        25 => 101_000,
        < 25 => 4_000 * turn,
        40 => 100_001,
        _ => 60_000,
    };

    /// <summary>A handler that answers <paramref name="turns"/> turns with one call each, then a final answer.</summary>
    private static RecordedHandler Handler(bool anthropic, int turns)
    {
        var handler = new RecordedHandler();
        for (var turn = 1; turn <= turns + 1; turn++)
        {
            var last = turn > turns;
            var tokens = InputTokens(turn).ToString(CultureInfo.InvariantCulture);
            var path = "{\"path\":\"src/" + turn.ToString(CultureInfo.InvariantCulture) + "\"}";
            handler.Then(anthropic
                ? last
                    ? "{\"content\":[{\"type\":\"text\",\"text\":\"done\"}],\"stop_reason\":\"end_turn\",\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}"
                    : "{\"content\":[{\"type\":\"tool_use\",\"id\":\"t" + turn + "\",\"name\":\"list_files\",\"input\":" + path + "}],\"stop_reason\":\"tool_use\",\"usage\":{\"input_tokens\":1000,\"cache_read_input_tokens\":" + (InputTokens(turn) - 1000) + ",\"output_tokens\":1}}"
                : last
                    ? "{\"choices\":[{\"message\":{\"content\":\"done\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":1,\"completion_tokens\":1}}"
                    : "{\"choices\":[{\"message\":{\"content\":null,\"tool_calls\":[{\"id\":\"t" + turn + "\",\"type\":\"function\",\"function\":{\"name\":\"list_files\",\"arguments\":" + JsonSerializer.Serialize(path) + "}}]},\"finish_reason\":\"tool_calls\"}],\"usage\":{\"prompt_tokens\":" + tokens + ",\"completion_tokens\":1}}");
        }

        return handler;
    }

    [Fact]
    public async Task FR634_101000_tokens_on_turn_25_replace_the_results_of_turns_1_to_15_in_one_request_and_the_boundary_stays()
    {
        var handler = Handler(anthropic: false, turns: 41);

        await LlmToolLoop.RunAsync(new MistralLlmProvider(new HttpClient(handler), LlmProviderProfiles.Options()), Request(), new ListFilesTool(), Ct, options: Trimming);

        var trimmed = handler.Requests.Select(r => ToolMessages(r.Json).Count(m => m.StartsWith(Note, StringComparison.Ordinal))).ToList();
        Assert.Equal(Enumerable.Repeat(0, 25), trimmed.Take(25));
        Assert.Equal(Enumerable.Repeat(15, 15), trimmed.Skip(25).Take(15)); // turns 26 to 40
        Assert.Equal([30, 30], trimmed.Skip(40)); // turn 40 passed 100,000 again

        var at26 = ToolMessages(handler.Requests[25].Json);
        Assert.Equal(25, at26.Count);
        Assert.Equal("""[Result removed to save space: list_files {"path":"src/1"}. Call the tool again if you need it.]""", at26[0]);
        Assert.All(at26.Take(15), m => Assert.StartsWith(Note, m, StringComparison.Ordinal));
        Assert.All(at26.Skip(15), m => Assert.Equal("README.md\nsrc/", m));

        // Between moves the conversation is only added to, so its prefix stays cached (§4.134).
        for (var i = 26; i < 40; i++)
        {
            var before = handler.Requests[i - 1].Json.GetProperty("messages").EnumerateArray().Select(m => m.GetRawText()).ToList();
            Assert.Equal(before, handler.Requests[i].Json.GetProperty("messages").EnumerateArray().Take(before.Count).Select(m => m.GetRawText()));
        }
    }

    [Fact]
    public async Task FR634_Anthropic_clears_the_same_results_with_context_editing_and_only_once_there_is_a_boundary()
    {
        var handler = Handler(anthropic: true, turns: 41);

        await LlmToolLoop.RunAsync(new AnthropicLlmProvider(new HttpClient(handler), LlmProviderProfiles.Options()), Request(), new ListFilesTool(), Ct, options: Trimming);

        for (var i = 0; i < handler.Requests.Count; i++)
        {
            var sent = handler.Requests[i];
            Assert.DoesNotContain(Note, sent.Body, StringComparison.Ordinal); // the history is sent whole
            if (i < 25)
            {
                Assert.False(sent.Json.TryGetProperty("context_management", out _));
                Assert.False(sent.Headers.ContainsKey("anthropic-beta"));
                continue;
            }

            Assert.Equal("context-management-2025-06-27", sent.Headers["anthropic-beta"]);
            var kept = i - (i < 40 ? 15 : 30); // i exchanges of one call each
            Assert.Equal(
                $$$"""{"edits":[{"type":"clear_tool_uses_20250919","trigger":{"type":"tool_uses","value":{{{kept}}}},"keep":{"type":"tool_uses","value":{{{kept}}}}}]}""",
                sent.Json.GetProperty("context_management").GetRawText());
        }
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR634_every_adapter_trims_and_keeps_the_providers_own_items(string name)
    {
        // Every recorded turn is over this threshold, so with one kept turn the third request trims the first.
        var handler = await RunRecordedAsync(name, new LlmToolLoopOptions { Trim = new LlmTrimOptions { ThresholdTokens = 1, KeepTurns = 1 } });

        var (second, third) = (handler.Requests[1], handler.Requests[2]);
        Assert.DoesNotContain(Note, second.Body, StringComparison.Ordinal);
        if (name == "anthropic")
        {
            Assert.DoesNotContain(Note, third.Body, StringComparison.Ordinal);
            Assert.Equal(1, third.Json.GetProperty("context_management").GetProperty("edits")[0].GetProperty("keep").GetProperty("value").GetInt32());
            return;
        }

        Assert.Equal(2, third.Body.Split(Note).Length);
        Assert.DoesNotContain("context_management", third.Body, StringComparison.Ordinal);

        // Apart from the trimmed result, the first exchange is sent as it was.
        var list = name switch { "openai" or "xai" => "input", "gemini" => "contents", _ => "messages" };
        var before = second.Json.GetProperty(list).EnumerateArray().Select(m => m.GetRawText()).ToList();
        var after = third.Json.GetProperty(list).EnumerateArray().Take(before.Count).Select(m => m.GetRawText()).ToList();
        Assert.Equal(before.SkipLast(1), after.SkipLast(1));
        Assert.NotEqual(before[^1], after[^1]);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR634_requests_are_the_same_bytes_without_options_and_with_trimming_that_is_not_needed(string name)
    {
        var without = await RunRecordedAsync(name, null);

        foreach (var options in new[] { new LlmToolLoopOptions(), Trimming })
        {
            var with = await RunRecordedAsync(name, options);
            Assert.Equal(without.Requests.Select(r => r.Body), with.Requests.Select(r => r.Body));
            Assert.Equal(without.Requests.Select(r => r.Headers.Keys.Order(StringComparer.Ordinal)), with.Requests.Select(r => r.Headers.Keys.Order(StringComparer.Ordinal)));
        }

        Assert.All(without.Requests, r => Assert.False(r.Headers.ContainsKey("anthropic-beta")));
        Assert.All(without.Requests, r => Assert.DoesNotContain("context_management", r.Body, StringComparison.Ordinal));
    }

    private static async Task<RecordedHandler> RunRecordedAsync(string name, LlmToolLoopOptions? options)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler()
            .Then(LlmProviderProfiles.Recorded(name, "tool-call.sse"))
            .Then(LlmProviderProfiles.Recorded(name, "tool-call.sse"))
            .Then(LlmProviderProfiles.Recorded(name, "final.sse"));
        await LlmToolLoop.RunAsync(profile.Create(new HttpClient(handler), LlmProviderProfiles.Options()), Request(profile.Model), new ListFilesTool(), Ct, options: options);
        Assert.Equal(3, handler.Requests.Count);
        return handler;
    }

    [Fact]
    public async Task FR634_without_reported_tokens_the_size_is_estimated_from_the_characters()
    {
        // 4 turns of 400 characters: over 300 tokens once three results are sent (turn 4), which leaves turns 3 and 4.
        var provider = new ToolLoopLimitsTests.Scripted(t => t.Exchanges.Count < 5
            ? new LlmToolTurn(string.Empty, [new LlmToolCall("c", "read", "{}")], 0, 1, "tool_use")
            : new LlmToolTurn("done", [], 0, 1, "stop"));
        var options = new LlmToolLoopOptions { Trim = new LlmTrimOptions { ThresholdTokens = 300, KeepTurns = 2 } };

        await LlmToolLoop.RunAsync(provider, Request(), new LongResults(), Ct, options: options);

        Assert.Equal([0, 0, 0, 0, 2, 2], provider.Requests.Select(r => r.TrimmedExchanges));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FR634_a_resumed_loop_keeps_the_boundary_or_works_it_out_again_the_same_way(bool saved)
    {
        // Suspended in turn 4, whose request passed the threshold: turns 1 and 2 are trimmed from then on.
        var provider = new ToolLoopLimitsTests.Scripted(t => t.Exchanges.Count switch
        {
            < 3 => new LlmToolTurn(string.Empty, [new LlmToolCall("c", "read", "{}")], 10, 1, "tool_use"),
            3 => new LlmToolTurn(string.Empty, [new LlmToolCall("w", "wait", "{}")], 310, 1, "tool_use"),
            _ => new LlmToolTurn("done", [], 10, 1, "stop"),
        });
        var options = new LlmToolLoopOptions { Trim = new LlmTrimOptions { ThresholdTokens = 300, KeepTurns = 2 } };
        var stopped = await Assert.ThrowsAsync<LlmToolLoopSuspendedException>(() => LlmToolLoop.RunAsync(provider, Request(), new LongResults(), Ct, options: options));
        var snapshot = stopped.Snapshot!;
        Assert.Equal((4, 2), (snapshot.Turn, snapshot.TrimmedExchanges));
        Assert.DoesNotContain(snapshot.Exchanges, e => e.Results.Any(r => r.Content.StartsWith(Note, StringComparison.Ordinal))); // saved whole

        var resume = new LlmToolLoopResume(snapshot.Exchanges, snapshot.Current with { Results = [new LlmToolResult("w", "ok", false)] }, snapshot.Turn)
        {
            TrimmedExchanges = saved ? snapshot.TrimmedExchanges : null,
        };
        await LlmToolLoop.ResumeAsync(provider, Request(), new LongResults(), resume, Ct, options: options);

        Assert.Equal((4, 2), (provider.Requests[^1].Exchanges.Count, provider.Requests[^1].TrimmedExchanges));
    }

    [Fact]
    public void FR634_the_note_is_one_line_with_shortened_arguments()
    {
        var note = LlmToolTrimming.Note(new LlmToolCall("c", "write_file", "{\n  \"path\": \"a.cs\",\n  \"content\": \"" + new string('x', 500) + "\"}"));

        Assert.StartsWith("""[Result removed to save space: write_file { "path": "a.cs", "content": "xxx""", note, StringComparison.Ordinal);
        Assert.EndsWith("xxx…. Call the tool again if you need it.]", note, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', note);
        Assert.True(note.Length < 220, note);
    }

    private static List<string> ToolMessages(JsonElement body) =>
        [.. body.GetProperty("messages").EnumerateArray().Where(m => m.GetProperty("role").GetString() == "tool").Select(m => m.GetProperty("content").GetString()!)];

    /// <summary>Every call returns 400 characters; <c>wait</c> suspends the loop.</summary>
    private sealed class LongResults : ILlmToolExecutor
    {
        public IReadOnlyList<LlmToolDefinition> Definitions { get; } = new ListFilesTool().Definitions;

        public bool LimitReached => false;

        public Task<LlmToolResult> ExecuteAsync(LlmToolCall toolCall, CancellationToken cancellationToken) => toolCall.Name == "wait"
            ? throw new LlmToolCallSuspendedException("waits", toolCall)
            : Task.FromResult(new LlmToolResult(toolCall.Id, new string('r', 400), false));

        public Task<string?> FallbackContextAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}
