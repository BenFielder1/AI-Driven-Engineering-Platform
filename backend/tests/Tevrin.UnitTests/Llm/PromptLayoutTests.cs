using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.UnitTests.Llm;

/// <summary>
/// FR-604, §4.134 acceptance: every adapter lays a request out so its stable part comes first; given two turns of one loop,
/// the second request starts with exactly the bytes of the first up to its last stable block. Anthropic gets cache markers
/// after parts 2, 3 and 4 and on the newest message (at most 4); OpenAI and xAI a stable cache key of project and agent.
/// Recorded responses only; no test calls a real API.
/// </summary>
public sealed class PromptLayoutTests
{
    private static readonly Guid ProjectId = Guid.Parse("0193f3a0-1111-7000-8000-000000000001");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Providers => LlmProviderProfiles.Names;

    /// <summary>The SDLC and engine layout: system text as part 2, the user message as the stable parts 3 and 4.</summary>
    private static LlmRequest Request(LlmProviderProfile profile, LlmPromptParts? parts = null, string agent = "code_generator") =>
        LlmPromptLayout.Build(
            parts ?? new LlmPromptParts("You are the code generator. Rules: …") { Material = "Specification index …\nThis step: …" },
            ProjectId,
            agent,
            profile.Model,
            maxTokens: 4096,
            apiKey: LlmProviderProfiles.ApiKey);

    /// <summary>Runs a two-turn tool loop (a call, then the answer) and returns both request bodies.</summary>
    private static async Task<(JsonElement First, JsonElement Second)> TwoTurnsAsync(string name, LlmRequest? request = null, ILlmToolExecutor? tools = null)
    {
        var profile = LlmProviderProfiles.Get(name);
        var handler = new RecordedHandler()
            .Then(LlmProviderProfiles.Recorded(name, "tool-call.sse"))
            .Then(LlmProviderProfiles.Recorded(name, "final.sse"));
        var provider = profile.Create(new HttpClient(handler), LlmProviderProfiles.Options());

        await LlmToolLoop.RunAsync(provider, request ?? Request(profile), tools ?? new TwoTools(), Ct);

        Assert.Equal(2, handler.Requests.Count);
        return (handler.Requests[0].Json, handler.Requests[1].Json);
    }

    /// <summary>
    /// The stable part of a request as sent, in the provider's order (parts 1 to 4): the tools, the system text and the
    /// stable first message, each as its exact JSON.
    /// </summary>
    private static string StablePrefix(string name, JsonElement body) => name switch
    {
        "anthropic" => Raw(body, "tools") + Raw(body, "system") + body.GetProperty("messages")[0].GetRawText(),
        "openai" or "xai" => Raw(body, "tools") + body.GetProperty("input")[0].GetRawText() + body.GetProperty("input")[1].GetRawText(),
        "gemini" => Raw(body, "tools") + Raw(body, "systemInstruction") + body.GetProperty("contents")[0].GetRawText(),
        _ => Raw(body, "tools") + body.GetProperty("messages")[0].GetRawText() + body.GetProperty("messages")[1].GetRawText(),
    };

    /// <summary>The conversation list of a request (messages, input items or contents).</summary>
    private static List<JsonElement> Conversation(string name, JsonElement body) => body.GetProperty(name switch
    {
        "openai" or "xai" => "input",
        "gemini" => "contents",
        _ => "messages",
    }).EnumerateArray().ToList();

    private static string Raw(JsonElement body, string property) => body.GetProperty(property).GetRawText();

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR604_the_second_turn_starts_with_exactly_the_bytes_of_the_first_up_to_its_last_stable_block(string name)
    {
        var (first, second) = await TwoTurnsAsync(name);

        Assert.Equal(StablePrefix(name, first), StablePrefix(name, second));

        // The conversation is only ever added to: the first request's items come back unchanged (Anthropic's newest-message
        // marker moves to the newest message, the only difference).
        var before = Conversation(name, first).Select(WithoutMarkers).ToList();
        var after = Conversation(name, second).Select(WithoutMarkers).ToList();
        Assert.True(after.Count > before.Count);
        Assert.Equal(before, after.Take(before.Count));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FR604_tools_are_sent_in_a_fixed_order_by_name(string name)
    {
        var (first, second) = await TwoTurnsAsync(name);

        foreach (var body in new[] { first, second })
        {
            var tools = body.GetProperty("tools").GetRawText();
            Assert.True(tools.IndexOf("a_read_file", StringComparison.Ordinal) < tools.IndexOf("list_files", StringComparison.Ordinal), tools);
        }

        Assert.Equal(["a_read_file", "list_files"], LlmPromptLayout.Tools(new TwoTools().Definitions).Select(t => t.Name));
    }

    [Fact]
    public async Task FR604_Anthropic_marks_the_system_text_the_stable_first_message_and_the_newest_message()
    {
        var (first, second) = await TwoTurnsAsync("anthropic");

        // Turn 1: the stable first message is also the newest, so it has one marker; the system text has one.
        var system = Assert.Single(first.GetProperty("system").EnumerateArray());
        Assert.True(HasMarker(system));
        Assert.True(HasMarker(first.GetProperty("messages")[0].GetProperty("content")[0]));
        Assert.Equal(2, Markers(first));

        // Turn 2: the same two, plus the newest message's last block (the tool result).
        var messages = second.GetProperty("messages").EnumerateArray().ToList();
        Assert.True(HasMarker(messages[0].GetProperty("content")[0]));
        Assert.DoesNotContain(messages[1].GetProperty("content").EnumerateArray(), HasMarker);
        Assert.True(HasMarker(messages[2].GetProperty("content").EnumerateArray().Last()));
        Assert.Equal(3, Markers(second));
    }

    [Fact]
    public async Task FR604_Anthropic_puts_at_most_four_markers_after_parts_2_3_and_4_and_on_the_newest_message()
    {
        var profile = LlmProviderProfiles.Get("anthropic");
        var parts = new LlmPromptParts("Role and rules. ") { Project = "Specification index. ", Stage = "This step." };
        var request = LlmPromptLayout.Build(parts, ProjectId, "backend-engineer", profile.Model, [new LlmMessage(LlmRole.User, "Begin.")], 4096, apiKey: LlmProviderProfiles.ApiKey);

        var (first, second) = await TwoTurnsAsync("anthropic", request);

        foreach (var body in new[] { first, second })
        {
            var blocks = body.GetProperty("system").EnumerateArray().ToList();
            Assert.Equal(["Role and rules. ", "Specification index. ", "This step."], blocks.Select(b => b.GetProperty("text").GetString()));
            Assert.All(blocks, b => Assert.True(HasMarker(b)));
            Assert.True(HasMarker(body.GetProperty("messages").EnumerateArray().Last().GetProperty("content").EnumerateArray().Last()));
            Assert.Equal(4, Markers(body));
        }

        // With the step's material in the first message as well, the system text keeps markers on its last two parts.
        var withMaterial = LlmPromptLayout.Build(parts with { Material = "Files …" }, ProjectId, "backend-engineer", profile.Model, maxTokens: 4096, apiKey: LlmProviderProfiles.ApiKey);
        var (_, later) = await TwoTurnsAsync("anthropic", withMaterial);
        Assert.Equal([false, true, true], later.GetProperty("system").EnumerateArray().Select(HasMarker));
        Assert.Equal(4, Markers(later));
    }

    [Fact]
    public async Task FR604_OpenAI_sends_the_system_text_as_the_first_developer_message_and_never_as_instructions()
    {
        var (first, _) = await TwoTurnsAsync("openai");

        var developer = first.GetProperty("input")[0];
        Assert.Equal(("developer", "You are the code generator. Rules: …"), (developer.GetProperty("role").GetString(), developer.GetProperty("content").GetString()));
        Assert.False(first.TryGetProperty("instructions", out _));
    }

    [Theory]
    [InlineData("openai")]
    [InlineData("xai")]
    public async Task FR604_OpenAI_and_xAI_send_a_cache_key_of_project_and_agent_on_every_turn(string name)
    {
        var (first, second) = await TwoTurnsAsync(name);

        var key = LlmPromptLayout.CacheKey(ProjectId, "code_generator");
        Assert.Equal([key, key], new[] { first, second }.Select(b => b.GetProperty("prompt_cache_key").GetString()));
    }

    [Theory]
    [InlineData("gemini")]
    [InlineData("mistral")]
    [InlineData("openrouter")]
    public async Task FR604_the_other_providers_rely_on_automatic_caching_and_carry_no_markers_or_key(string name)
    {
        var (first, second) = await TwoTurnsAsync(name);

        foreach (var body in new[] { first, second })
        {
            Assert.DoesNotContain("cache_control", body.GetRawText(), StringComparison.Ordinal);
            Assert.DoesNotContain("prompt_cache_key", body.GetRawText(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FR604_the_cache_key_is_a_stable_hash_of_project_and_agent()
    {
        var key = LlmPromptLayout.CacheKey(ProjectId, "code_generator");

        Assert.Equal(key, LlmPromptLayout.CacheKey(ProjectId, "code_generator"));
        Assert.NotEqual(key, LlmPromptLayout.CacheKey(ProjectId, "code_review"));
        Assert.NotEqual(key, LlmPromptLayout.CacheKey(Guid.Parse("0193f3a0-1111-7000-8000-000000000002"), "code_generator"));
        Assert.StartsWith(LlmPromptLayout.CacheKeyPrefix, key, StringComparison.Ordinal);
        Assert.Equal(LlmPromptLayout.CacheKeyPrefix.Length + 32, key.Length);
        Assert.DoesNotContain(ProjectId.ToString("N")[..12], key, StringComparison.Ordinal);
        Assert.DoesNotContain("code_generator", key, StringComparison.Ordinal);
    }

    [Fact]
    public void FR604_the_layout_keeps_the_system_text_and_user_message_unchanged()
    {
        // Golden-frozen prompts keep their text and order (CLAUDE.md, §4.134): the system text is the parts joined, the
        // user message is the material as given.
        var request = LlmPromptLayout.Build(new LlmPromptParts("System.") { Project = " Project.", Stage = " Step.", Material = "User." }, ProjectId, "spec_generator", "m");

        Assert.Equal("System. Project. Step.", request.System);
        Assert.Equal(["System.", " Project.", " Step."], request.SystemParts);
        Assert.Equal((LlmRole.User, "User."), (Assert.Single(request.Messages).Role, request.Messages[0].Content));
        Assert.True(request.FirstMessageStable);
        Assert.Equal(("spec_generator", LlmPromptLayout.CacheKey(ProjectId, "spec_generator")), (request.Agent, request.CacheKey));

        var plain = LlmPromptLayout.Build(new LlmPromptParts("System."), ProjectId, "a", "m", [new LlmMessage(LlmRole.User, "Hi")]);
        Assert.Equal(["System."], plain.SystemParts!);
        Assert.Equal((false, "Hi"), (plain.FirstMessageStable, plain.Messages[0].Content));
    }

    private static bool HasMarker(JsonElement block) =>
        block.ValueKind == JsonValueKind.Object && block.TryGetProperty("cache_control", out var marker) && marker.GetProperty("type").GetString() == "ephemeral";

    private static int Markers(JsonElement body) => CountMarkers(JsonNode.Parse(body.GetRawText()));

    private static int CountMarkers(JsonNode? node) => node switch
    {
        JsonObject obj => (obj.ContainsKey("cache_control") ? 1 : 0) + obj.Sum(p => CountMarkers(p.Value)),
        JsonArray array => array.Sum(CountMarkers),
        _ => 0,
    };

    /// <summary>An item's JSON without cache markers, with a single text block written as its text (as Anthropic reads it).</summary>
    private static string WithoutMarkers(JsonElement item)
    {
        var node = JsonNode.Parse(item.GetRawText())!;
        Strip(node);
        if (node is JsonObject obj && obj["content"] is JsonArray { Count: 1 } blocks
            && blocks[0] is JsonObject { Count: 2 } only && only["type"]?.GetValue<string>() == "text")
        {
            obj["content"] = only["text"]!.GetValue<string>();
        }

        return node.ToJsonString();
    }

    private static void Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                obj.Remove("cache_control");
                foreach (var (_, value) in obj)
                {
                    Strip(value);
                }

                break;
            case JsonArray array:
                foreach (var value in array)
                {
                    Strip(value);
                }

                break;
        }
    }

    /// <summary><see cref="ListFilesTool"/> with a second tool declared after it, whose name sorts first.</summary>
    private sealed class TwoTools : ILlmToolExecutor
    {
        private readonly ListFilesTool _inner = new();

        public IReadOnlyList<LlmToolDefinition> Definitions { get; } =
        [
            .. new ListFilesTool().Definitions,
            new("a_read_file", "Read a file.", JsonDocument.Parse("""{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}""").RootElement.Clone()),
        ];

        public bool LimitReached => false;

        public Task<LlmToolResult> ExecuteAsync(LlmToolCall toolCall, CancellationToken cancellationToken) => _inner.ExecuteAsync(toolCall, cancellationToken);

        public Task<string?> FallbackContextAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}
