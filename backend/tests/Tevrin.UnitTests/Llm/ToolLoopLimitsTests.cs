using System.Collections.Concurrent;
using System.Text.Json;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>
/// FR-629, FR-631, FR-632, §4.136: the tool loop's options: the turn limit, the one hand-off turn at a limit, reads of a
/// turn running together, and the callback after a turn's calls. Fake providers and recorded responses only.
/// </summary>
public sealed class ToolLoopLimitsTests
{
    private const string HandOff = "You reached a limit. Write a hand-off: done, left, learned.";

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

    private static LlmToolTurn Calls(params string[] names) =>
        new("working", [.. names.Select((n, i) => new LlmToolCall($"c{i + 1}", n, "{}"))], 10, 5, "tool_use") { CachedInputTokens = 4, CacheWriteTokens = 2 };

    private static LlmToolTurn Answer(string text, string stop = "end_turn") => new(text, [], 10, 5, stop) { CachedInputTokens = 4, CacheWriteTokens = 2 };

    [Theory]
    [InlineData(LlmToolLoopLimit.Calls)]
    [InlineData(LlmToolLoopLimit.Bytes)]
    public async Task FR632_at_the_executors_limit_the_model_gets_one_hand_off_turn_without_tools(LlmToolLoopLimit limit)
    {
        var provider = new Scripted(t => t.ForceFinalAnswer ? Answer("Done: a. Left: b.") : Calls("read"));
        var tools = new Tools { MaxCalls = 3, ReachedLimit = limit };
        var asked = new List<LlmTurnTokens>();

        var result = await LlmToolLoop.RunAsync(
            provider,
            Request(),
            tools,
            Ct,
            (tokens, _) =>
            {
                asked.Add(tokens);
                return Task.FromResult(true);
            },
            new LlmToolLoopOptions { HandOffPrompt = HandOff });

        Assert.Equal(("Done: a. Left: b.", 4, true, limit), (result.Completion.Text, result.Turns, result.IsHandOff, result.Limit));
        Assert.Equal([false, false, false, true], provider.Requests.Select(r => r.ForceFinalAnswer));
        Assert.All(provider.Requests.SkipLast(1), r => Assert.Empty(r.TrailingMessages));
        Assert.Equal(new LlmMessage(LlmRole.User, HandOff), Assert.Single(provider.Requests[^1].TrailingMessages));

        // The sums include the hand-off turn, and the budget is asked before it.
        Assert.Equal((40, 16, 8, 20), (result.Completion.InputTokens, result.Completion.CachedInputTokens, result.Completion.CacheWriteTokens, result.Completion.OutputTokens));
        Assert.Equal([new(10, 5), new(20, 10), new(30, 15)], asked);
    }

    [Fact]
    public async Task FR632_at_the_turn_limit_the_last_turn_is_the_hand_off_even_when_the_model_still_calls_tools()
    {
        var provider = new Scripted(_ => Calls("read"));
        var tools = new Tools();

        var result = await LlmToolLoop.RunAsync(provider, Request(), tools, Ct, options: new LlmToolLoopOptions { MaxTurns = 5, HandOffPrompt = HandOff });

        Assert.Equal((5, true, LlmToolLoopLimit.Turns), (result.Turns, result.IsHandOff, result.Limit));
        Assert.Equal((5, 4), (provider.Requests.Count, tools.Ran.Count));
        Assert.Equal(HandOff, Assert.Single(provider.Requests[^1].TrailingMessages).Content);
    }

    [Fact]
    public async Task FR632_a_hand_off_cut_off_by_the_output_cap_is_not_continued()
    {
        var provider = new Scripted(t => t.ForceFinalAnswer ? Answer("Done: a", "max_tokens") : Calls("read"));

        var result = await LlmToolLoop.RunAsync(provider, Request(), new Tools { MaxCalls = 1 }, Ct, options: new LlmToolLoopOptions { HandOffPrompt = HandOff });

        Assert.Equal((2, 0, "Done: a"), (provider.Requests.Count, result.Continuations, result.Completion.Text));
        Assert.Equal([LlmToolLoop.OutputTruncatedWarning], result.Warnings);
    }

    [Fact]
    public async Task FR632_a_normal_final_answer_is_not_a_hand_off_and_a_limit_without_a_prompt_is_only_forced()
    {
        var finished = await LlmToolLoop.RunAsync(
            new Scripted(t => t.Exchanges.Count == 0 ? Calls("read") : Answer("notes")), Request(), new Tools(), Ct, options: new LlmToolLoopOptions { HandOffPrompt = HandOff });
        Assert.Equal((false, null), (finished.IsHandOff, finished.Limit));

        var forced = new Scripted(t => t.ForceFinalAnswer ? Answer("answer") : Calls("read"));
        var result = await LlmToolLoop.RunAsync(forced, Request(), new Tools { MaxCalls = 1 }, Ct);
        Assert.Equal((false, LlmToolLoopLimit.Calls), (result.IsHandOff, result.Limit));
        Assert.Empty(forced.Requests[^1].TrailingMessages);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR632_every_adapter_sends_the_hand_off_prompt_in_its_newest_message(string name)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler()
            .Then(LlmProviderProfiles.Recorded(name, "tool-call.sse"))
            .Then(LlmProviderProfiles.Recorded(name, "final.sse"));
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        var result = await LlmToolLoop.RunAsync(provider, Request(profile.Model), new ListFilesTool(), Ct, options: new LlmToolLoopOptions { MaxTurns = 2, HandOffPrompt = HandOff });

        Assert.True(result.IsHandOff);
        var body = handler.Requests[1].Json;
        profile.AssertForced(body);
        var list = body.GetProperty(name switch { "openai" or "xai" => "input", "gemini" => "contents", _ => "messages" }).EnumerateArray().ToList();
        Assert.Contains(HandOff, list[^1].GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(HandOff, string.Concat(list.SkipLast(1).Select(m => m.GetRawText())), StringComparison.Ordinal);

        // Mistral takes no user message straight after a tool message, so there it ends the tool message.
        Assert.Equal(name == "mistral" ? "tool" : "user", list[^1].GetProperty("role").GetString());
        if (name == "mistral")
        {
            Assert.StartsWith("README.md", list[^1].GetProperty("content").GetString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FR629_consecutive_reads_run_together_and_results_keep_call_order()
    {
        var provider = new Scripted(t => t.Exchanges.Count == 0 ? Calls("read", "read", "read") : Answer("done"));

        // Each read waits until all three have started, and they finish in reverse order.
        var started = 0;
        var gates = Enumerable.Range(0, 3).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var tools = new Tools
        {
            Run = async call =>
            {
                var index = call.Id[1] - '1';
                if (Interlocked.Increment(ref started) == 3)
                {
                    gates[2].SetResult();
                }

                await gates[index].Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
                if (index > 0)
                {
                    gates[index - 1].SetResult();
                }
            },
        };

        await LlmToolLoop.RunAsync(provider, Request(), tools, Ct);

        Assert.Equal(["c1", "c2", "c3"], tools.Ran);
        Assert.Equal(["c3", "c2", "c1"], tools.Finished);
        Assert.Equal(["result c1", "result c2", "result c3"], provider.Requests[1].Exchanges[0].Results.Select(r => r.Content));
    }

    [Fact]
    public async Task FR629_a_write_waits_for_the_reads_before_it_and_the_reads_after_it_wait_for_the_write()
    {
        var provider = new Scripted(t => t.Exchanges.Count == 0 ? Calls("read", "read", "write", "write", "read", "read") : Answer("done"));

        // A pair of reads only finishes once both have started; every call logs its start and end.
        var log = new ConcurrentQueue<string>();
        var pairs = new Dictionary<string, TaskCompletionSource>
        {
            ["c2"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
            ["c6"] = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var tools = new Tools
        {
            Run = async call =>
            {
                log.Enqueue($"start {call.Id}");
                if (pairs.TryGetValue(call.Id, out var second))
                {
                    second.SetResult();
                }

                await (call.Id switch
                {
                    "c1" or "c2" => pairs["c2"].Task,
                    "c5" or "c6" => pairs["c6"].Task,
                    _ => Task.Delay(1, Ct),
                }).WaitAsync(TimeSpan.FromSeconds(30), Ct);
                log.Enqueue($"end {call.Id}");
            },
        };

        await LlmToolLoop.RunAsync(provider, Request(), tools, Ct);

        var events = log.ToList();
        Assert.Equal(["start c1", "start c2"], events.Take(2));
        Assert.Equal(["end c1", "end c2"], events.Skip(2).Take(2).Order(StringComparer.Ordinal));
        Assert.Equal(["start c3", "end c3", "start c4", "end c4", "start c5", "start c6"], events.Skip(4).Take(6));
        Assert.Equal(["end c5", "end c6"], events.Skip(10).Order(StringComparer.Ordinal));
        Assert.Equal(["c1", "c2", "c3", "c4", "c5", "c6"], provider.Requests[1].Exchanges[0].Results.Select(r => r.CallId));
    }

    [Fact]
    public async Task FR629_a_suspended_call_after_parallel_reads_keeps_their_results_and_the_loop_resumes()
    {
        var provider = new Scripted(t => t.Exchanges.Count == 0 ? Calls("read", "read", "wait", "read") : Answer("done"));
        var completed = new List<LlmCompletedTurn>();
        var options = new LlmToolLoopOptions
        {
            OnTurnCompleted = (turn, _) =>
            {
                completed.Add(turn);
                return Task.CompletedTask;
            },
        };

        var stopped = await Assert.ThrowsAsync<LlmToolLoopSuspendedException>(() => LlmToolLoop.RunAsync(provider, Request(), new Tools(), Ct, options: options));

        var snapshot = stopped.Snapshot!;
        Assert.Equal(["c1", "c2"], snapshot.Current.Results.Select(r => r.CallId));
        Assert.Equal("c3", snapshot.Waiting.Id);
        Assert.Empty(completed);

        var tools = new Tools();
        var resume = new LlmToolLoopResume(snapshot.Exchanges, snapshot.Current with { Results = [.. snapshot.Current.Results, new LlmToolResult("c3", "approved", false)] }, snapshot.Turn);
        var result = await LlmToolLoop.ResumeAsync(provider, Request(), tools, resume, Ct, options: options);

        Assert.Equal(("done", 2), (result.Completion.Text, result.Turns));
        Assert.Equal(["c4"], tools.Ran);
        Assert.Equal(["result c1", "result c2", "approved", "result c4"], provider.Requests[^1].Exchanges[0].Results.Select(r => r.Content));
        Assert.Equal((1, 4), (Assert.Single(completed).Turn, completed[0].Exchange.Results.Count));
    }

    [Fact]
    public async Task FR629_cancelling_stops_every_parallel_read_and_a_failure_waits_for_the_others()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var started = 0;
        var tools = new Tools
        {
            Run = async _ =>
            {
                if (Interlocked.Increment(ref started) == 2)
                {
                    await stop.CancelAsync();
                }

                await Task.Delay(Timeout.Infinite, stop.Token);
            },
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LlmToolLoop.RunAsync(new Scripted(_ => Calls("read", "read")), Request(), tools, stop.Token));
        Assert.Equal(2, started);

        var failing = new Tools
        {
            Run = async call =>
            {
                if (call.Id == "c1")
                {
                    throw new InvalidOperationException("broken");
                }

                await Task.Delay(30, Ct);
            },
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => LlmToolLoop.RunAsync(new Scripted(_ => Calls("read", "read")), Request(), failing, Ct));
        Assert.Equal(["c2"], failing.Finished);
    }

    [Fact]
    public async Task FR632_the_turn_callback_runs_after_each_turns_calls_and_before_the_next_model_turn()
    {
        var log = new List<string>();
        var provider = new Scripted(t =>
        {
            log.Add($"model {t.Exchanges.Count + 1}");
            return t.Exchanges.Count < 2 ? Calls("write") : Answer("done");
        });
        var tools = new Tools
        {
            Run = _ =>
            {
                log.Add("write");
                return Task.CompletedTask;
            },
        };

        await LlmToolLoop.RunAsync(provider, Request(), tools, Ct, options: new LlmToolLoopOptions
        {
            OnTurnCompleted = (turn, _) =>
            {
                log.Add($"completed {turn.Turn} {turn.Exchange.Results.Count} {turn.Tokens.InputTokens}");
                return Task.CompletedTask;
            },
        });

        Assert.Equal(["model 1", "write", "completed 1 1 10", "model 2", "write", "completed 2 1 20", "model 3"], log);
    }

    [Fact]
    public async Task FR631_limits_below_one_are_refused()
    {
        foreach (var options in new[]
        {
            new LlmToolLoopOptions { MaxTurns = 0 },
            new LlmToolLoopOptions { Trim = new LlmTrimOptions { KeepTurns = 0 } },
            new LlmToolLoopOptions { Trim = new LlmTrimOptions { ThresholdTokens = 0 } },
        })
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => LlmToolLoop.RunAsync(new Scripted(_ => Answer("x")), Request(), new Tools(), Ct, options: options));
        }
    }

    /// <summary>Answers each turn from its request and records the requests.</summary>
    internal sealed class Scripted(Func<LlmToolRequest, LlmToolTurn> answer) : ILlmProvider, IToolCallingLlmProvider
    {
        public List<LlmToolRequest> Requests { get; } = [];

        public LlmProvider Kind => LlmProvider.Fake;

        public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> SupportsToolsAsync(LlmRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<LlmToolTurn> CompleteTurnAsync(LlmToolRequest toolRequest, CancellationToken cancellationToken)
        {
            Requests.Add(toolRequest);
            return Task.FromResult(answer(toolRequest));
        }
    }

    /// <summary><c>read</c> (safe to run together), <c>write</c> (not) and <c>wait</c> (suspends the loop).</summary>
    internal sealed class Tools : ILlmToolExecutor
    {
        private static readonly JsonElement Schema = JsonDocument.Parse("""{"type":"object"}""").RootElement.Clone();

        public int MaxCalls { get; init; } = int.MaxValue;

        public Func<LlmToolCall, Task> Run { get; init; } = _ => Task.CompletedTask;

        /// <summary>The call ids in the order they started.</summary>
        public List<string> Ran { get; } = [];

        /// <summary>The call ids in the order they finished.</summary>
        public ConcurrentQueue<string> Finished { get; } = new();

        public IReadOnlyList<LlmToolDefinition> Definitions { get; } = [new("read", "Read.", Schema), new("write", "Write.", Schema), new("wait", "Wait.", Schema)];

        public bool LimitReached => Ran.Count >= MaxCalls;

        public LlmToolLoopLimit ReachedLimit { get; init; }

        public bool CanRunConcurrently(LlmToolCall toolCall) => toolCall.Name == "read";

        public async Task<LlmToolResult> ExecuteAsync(LlmToolCall toolCall, CancellationToken cancellationToken)
        {
            if (toolCall.Name == "wait")
            {
                throw new LlmToolCallSuspendedException("waits", toolCall);
            }

            Ran.Add(toolCall.Id);
            await Run(toolCall);
            Finished.Enqueue(toolCall.Id);
            return new LlmToolResult(toolCall.Id, $"result {toolCall.Id}", false);
        }

        public Task<string?> FallbackContextAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}
