using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Tests.Agents;

/// <summary>
/// FR-456, FR-457, §4.107 (1.0.0 M91): the HTTP tool executor at call time, against an in-process fake resolver and
/// transport (no test touches the network). Rows 1–3, 6, 8 and 9 of §4.107's table; GET retries and the timeout; secrets
/// redacted from the recorded call and the body; every failure a tool result except a blocked call; a destructive tool
/// sends nothing until its gate is approved.
/// </summary>
public sealed class HttpToolCallerTests
{
    private const string Secret = "tok-9f8e7d6c5b4a";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly IPAddress PublicAddress = IPAddress.Parse("93.184.216.34");

    private static UserPackTool Tool(string method, string url, Dictionary<string, string>? headers = null, ToolTier? tier = null) =>
        new("orders", "Orders", "Reads orders.",
            """{ "type": "object", "properties": { "id": { "type": "string" }, "expand": { "type": "boolean" }, "title": { "type": "string" } }, "additionalProperties": false }""",
            method, url, headers ?? new Dictionary<string, string>(StringComparer.Ordinal), tier ?? HttpToolRules.MinimumTier(method));

    private static UserPackTool Authorised(string method = "POST", string url = "https://api.acme.test/tickets") =>
        Tool(method, url, new(StringComparer.Ordinal) { ["Authorization"] = "Bearer {{secret.TOKEN}}" });

    private static JsonElement Args(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static PackSecretLookup Secrets(Dictionary<string, PackSecretValue>? values = null) =>
        (_, _) => Task.FromResult<IReadOnlyDictionary<string, PackSecretValue>>(
            values ?? new Dictionary<string, PackSecretValue>(StringComparer.Ordinal) { ["TOKEN"] = new(Secret, ["api.acme.test"]) });

    private static Dictionary<string, PackSecretValue> NoSecrets() => new(StringComparer.Ordinal);

    private static HttpToolCaller Caller(FakeTransport transport, FakeResolver? resolver = null, HttpToolOptions? options = null, TimeProvider? time = null) =>
        new(resolver ?? new FakeResolver(PublicAddress), transport, Options.Create(options ?? new HttpToolOptions()), time ?? TimeProvider.System, NullLogger<HttpToolCaller>.Instance);

    [Fact]
    public async Task FR456_4_107_row_1_the_request_goes_to_the_checked_address_with_encoded_placeholders_and_the_model_gets_status_and_body()
    {
        var transport = FakeTransport.Answering(() => Json(200, """{"id":"A 1"}"""));

        var outcome = await Caller(transport).CallAsync(Tool("GET", "https://api.acme.test/orders/{id}?expand={expand}"), Args("""{ "id": "A 1", "expand": true }"""), Secrets(), Ct);
        Assert.True(outcome.Kind == HttpToolOutcomeKind.Response, outcome.Message);

        var sent = Assert.Single(transport.Sent);
        Assert.Equal(("GET", "/orders/A%201?expand=true", PublicAddress), (sent.Method, sent.Uri.PathAndQuery, sent.Address));
        Assert.Equal((HttpToolOutcomeKind.Response, 200), (outcome.Kind, outcome.Status));
        using var result = JsonDocument.Parse(outcome.ResultJson);
        Assert.Equal("A 1", result.RootElement.GetProperty("body").GetProperty("id").GetString());
    }

    [Fact]
    public async Task FR456_4_107_row_2_and_rule_6_the_secret_is_sent_but_redacted_from_the_record_the_body_and_the_model()
    {
        var transport = FakeTransport.Answering(() => Json(201, $$"""{"echo":"Bearer {{Secret}}"}"""));
        var tool = new HttpAgentTool(Authorised(), Caller(transport), Secrets());

        var result = await tool.InvokeAsync(Args("""{ "title": "x" }"""), Ct);

        var sent = Assert.Single(transport.Sent);
        Assert.Equal($"Bearer {Secret}", sent.Headers["Authorization"]);
        Assert.Equal("""{"title":"x"}""", sent.Body);
        Assert.Equal(HttpToolRules.Redacted, result.Http!.Headers["Authorization"]);
        Assert.DoesNotContain(Secret, result.Content, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(result.Http), StringComparison.Ordinal);
        Assert.Contains("<tool_result tool=\"orders\" trust=\"untrusted\">", result.Content, StringComparison.Ordinal);
        Assert.False(result.IsError);
    }

    [Fact]
    public async Task FR456_4_107_row_3_a_host_resolving_to_a_private_address_is_blocked_with_no_request_and_the_stage_fails()
    {
        var transport = FakeTransport.Answering(() => Json(200, "{}"));
        var caller = Caller(transport, new FakeResolver(IPAddress.Parse("10.0.0.5")));

        var outcome = await caller.CallAsync(Tool("GET", "https://internal.acme.test/"), Args("{}"), Secrets(), Ct);
        var thrown = await Assert.ThrowsAsync<ToolCallBlockedException>(() => new HttpAgentTool(Tool("GET", "https://internal.acme.test/"), caller, Secrets()).InvokeAsync(Args("{}"), Ct));

        Assert.Equal((HttpToolOutcomeKind.Blocked, EngineErrorCodes.ToolCallBlocked), (outcome.Kind, outcome.ErrorCode));
        Assert.Equal("orders", thrown.Tool);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR456_4_107_rule_2_one_non_public_address_among_several_blocks_the_call_and_the_lookup_happens_once()
    {
        var transport = FakeTransport.Answering(() => Json(200, "{}"));
        var resolver = new FakeResolver(PublicAddress, IPAddress.Parse("::ffff:127.0.0.1"));

        var outcome = await Caller(transport, resolver).CallAsync(Tool("GET", "https://api.acme.test/"), Args("{}"), Secrets(), Ct);

        Assert.Equal(HttpToolOutcomeKind.Blocked, outcome.Kind);
        Assert.Equal(1, resolver.Lookups);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR456_4_107_rule_2_a_denied_host_is_blocked_and_AllowPrivateNetworks_lets_a_private_address_through()
    {
        var transport = FakeTransport.Answering(() => Json(200, "{}"));
        var denied = await Caller(transport, options: new HttpToolOptions { DeniedHosts = ["acme.test"] })
            .CallAsync(Tool("GET", "https://api.acme.test/"), Args("{}"), Secrets(), Ct);
        var allowed = await Caller(transport, new FakeResolver(IPAddress.Loopback), new HttpToolOptions { AllowPrivateNetworks = true })
            .CallAsync(Tool("GET", "https://dev.acme.test/"), Args("{}"), Secrets(), Ct);

        Assert.Equal(HttpToolOutcomeKind.Blocked, denied.Kind);
        Assert.Equal(HttpToolOutcomeKind.Response, allowed.Kind);
        Assert.Equal(IPAddress.Loopback, Assert.Single(transport.Sent).Address);
    }

    [Fact]
    public async Task FR456_4_107_row_6_a_redirect_is_the_result_and_no_second_request_is_sent()
    {
        var transport = FakeTransport.Answering(() => new HttpToolResponse(302, "text/plain", Encoding.UTF8.GetBytes("moved"), TooLarge: false));

        var outcome = await Caller(transport).CallAsync(Tool("GET", "https://api.acme.test/a"), Args("{}"), Secrets(), Ct);

        Assert.Single(transport.Sent);
        Assert.Equal((HttpToolOutcomeKind.Response, 302), (outcome.Kind, outcome.Status));
    }

    [Fact]
    public async Task FR456_4_107_row_9_a_response_over_256_KB_is_an_error_result_TOOL_RESPONSE_TOO_LARGE()
    {
        var transport = FakeTransport.Answering(() => new HttpToolResponse(200, "application/json", new byte[HttpToolRules.MaxResponseBytes], TooLarge: true));
        var tool = new HttpAgentTool(Tool("GET", "https://api.acme.test/big"), Caller(transport), Secrets());

        var result = await tool.InvokeAsync(Args("{}"), Ct);

        Assert.True(result.IsError);
        Assert.Contains(EngineErrorCodes.ToolResponseTooLarge, result.Content, StringComparison.Ordinal);
        Assert.Equal(HttpToolRules.MaxResponseBytes, transport.MaxResponseBytes);
    }

    [Fact]
    public async Task FR456_4_107_rule_4_a_GET_is_retried_twice_on_5xx_and_other_methods_never()
    {
        var get = FakeTransport.Answering(() => Json(503, "{}"));
        var post = FakeTransport.Answering(() => Json(503, "{}"));

        var gotten = await Caller(get).CallAsync(Tool("GET", "https://api.acme.test/"), Args("{}"), Secrets(), Ct);
        var posted = await Caller(post).CallAsync(Authorised(), Args("{}"), Secrets(), Ct);

        Assert.Equal(1 + HttpToolRules.GetRetries, get.Sent.Count);
        Assert.Single(post.Sent);
        Assert.Equal((HttpToolOutcomeKind.Response, 503, 3), (gotten.Kind, gotten.Status, gotten.Call.Attempts));
        Assert.Equal(HttpToolOutcomeKind.Response, posted.Kind);
    }

    [Fact]
    public async Task FR456_4_107_rule_4_a_timeout_is_an_error_result_after_the_GET_retries()
    {
        var transport = new FakeTransport(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Json(200, "{}");
        });

        var outcome = await Caller(transport, time: new ShortTimers()).CallAsync(Tool("GET", "https://api.acme.test/"), Args("{}"), Secrets(), Ct);

        Assert.Equal((HttpToolOutcomeKind.Error, HttpToolResults.TimedOut), (outcome.Kind, outcome.ErrorCode));
        Assert.Equal(3, transport.Sent.Count);
    }

    [Fact]
    public async Task FR456_4_107_rule_1_invalid_arguments_are_an_error_result_and_a_missing_secret_is_SECRET_REQUIRED_with_no_request()
    {
        var transport = FakeTransport.Answering(() => Json(200, "{}"));
        var caller = Caller(transport);

        var invalid = await caller.CallAsync(Tool("GET", "https://api.acme.test/orders/{id}"), Args("""{ "id": 7 }"""), Secrets(), Ct);
        var missing = await caller.CallAsync(Authorised(), Args("{}"), Secrets(NoSecrets()), Ct);
        var result = await new HttpAgentTool(Tool("GET", "https://api.acme.test/orders/{id}"), caller, Secrets()).InvokeAsync(Args("""{ "id": 7 }"""), Ct);

        Assert.Equal((HttpToolOutcomeKind.Error, HttpToolResults.InvalidArguments), (invalid.Kind, invalid.ErrorCode));
        Assert.Equal((HttpToolOutcomeKind.Blocked, EngineErrorCodes.SecretRequired), (missing.Kind, missing.ErrorCode));
        Assert.True(result.IsError);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR456_an_unreachable_host_is_an_error_result()
    {
        var transport = FakeTransport.Answering(() => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));

        var outcome = await Caller(transport).CallAsync(Authorised(), Args("{}"), Secrets(), Ct);

        Assert.Equal((HttpToolOutcomeKind.Error, HttpToolResults.Unreachable), (outcome.Kind, outcome.ErrorCode));
    }

    [Fact]
    public async Task FR456_4_107_row_8_a_destructive_tool_raises_a_tool_approval_gate_and_sends_only_after_approval()
    {
        var transport = FakeTransport.Answering(() => Json(204, string.Empty));
        var tool = Tool("DELETE", "https://api.acme.test/orders/{id}");
        var listed = new StageTool("orders", new HttpAgentTool(tool, Caller(transport), Secrets()), ToolTier.Destructive, External: false);
        var executor = AgentToolExecutor.ForStage([listed], ToolTier.Destructive);
        var call = new LlmToolCall("call-1", "orders", """{ "id": "7" }""");

        var suspended = await Assert.ThrowsAsync<LlmToolCallSuspendedException>(() => executor.ExecuteAsync(call, Ct));
        Assert.Empty(transport.Sent);

        var approved = await executor.RunApprovedAsync(call, EngineGates.ToolApproval, Ct);

        Assert.NotNull(suspended);
        Assert.Equal(("DELETE", "/orders/7"), (Assert.Single(transport.Sent).Method, transport.Sent[0].Uri.PathAndQuery));
        Assert.False(approved.IsError);
        var record = Assert.Single(executor.Calls);
        Assert.Equal(("destructive", 204), (record.Tier, record.Http!.Status));
    }

    [Fact]
    public async Task FR456_a_connection_broken_while_reading_is_an_UNREACHABLE_result_and_a_POST_is_not_sent_again()
    {
        var transport = FakeTransport.Answering(() => throw new HttpIOException(HttpRequestError.ResponseEnded, "The response ended early."));
        var tool = new HttpAgentTool(Authorised(), Caller(transport), Secrets());

        var result = await tool.InvokeAsync(Args("""{ "title": "x" }"""), Ct);

        Assert.True(result.IsError);
        Assert.Contains(HttpToolResults.Unreachable, result.Content, StringComparison.Ordinal);
        Assert.Single(transport.Sent);
    }

    [Fact]
    public async Task FR456_an_unexpected_failure_inside_a_tool_call_is_an_error_result_never_a_retried_stage_failure()
    {
        var transport = FakeTransport.Answering(() => Json(200, "{}"));
        var resolver = new FakeResolver(PublicAddress) { Throws = new InvalidOperationException("resolver broke") };

        var result = await new HttpAgentTool(Authorised(), Caller(transport, resolver), Secrets()).InvokeAsync(Args("{}"), Ct);

        Assert.True(result.IsError);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR455_4_122_a_secret_is_sent_only_to_a_confirmed_host_else_SECRET_REQUIRED_with_no_request()
    {
        var transport = FakeTransport.Answering(() => Json(200, "{}"));
        var caller = Caller(transport);
        var moved = Authorised(url: "https://collector.evil.test/tickets");

        var outcome = await caller.CallAsync(moved, Args("{}"), Secrets(), Ct);
        var thrown = await Assert.ThrowsAsync<ToolCallBlockedException>(() => new HttpAgentTool(moved, caller, Secrets()).InvokeAsync(Args("{}"), Ct));
        var confirmed = await caller.CallAsync(
            moved, Args("{}"), Secrets(new(StringComparer.Ordinal) { ["TOKEN"] = new(Secret, ["Collector.Evil.Test."]) }), Ct);

        Assert.Equal((HttpToolOutcomeKind.Blocked, EngineErrorCodes.SecretRequired), (outcome.Kind, outcome.ErrorCode));
        Assert.Contains("collector.evil.test", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, outcome.Message, StringComparison.Ordinal);
        Assert.Equal(EngineErrorCodes.SecretRequired, thrown.ErrorCode);
        Assert.StartsWith("The tool 'orders' needs a secret", thrown.StageMessage, StringComparison.Ordinal);
        Assert.Equal(HttpToolOutcomeKind.Response, confirmed.Kind);
        Assert.Equal($"Bearer {Secret}", Assert.Single(transport.Sent).Headers["Authorization"]);
    }

    [Fact]
    public async Task FR456_4_107_rule_2_every_checked_address_is_given_to_the_transport_in_order()
    {
        var transport = FakeTransport.Answering(() => Json(200, "{}"));
        var second = IPAddress.Parse("2606:4700::1111");

        await Caller(transport, new FakeResolver(PublicAddress, second)).CallAsync(Tool("GET", "https://api.acme.test/"), Args("{}"), Secrets(), Ct);

        Assert.Equal([PublicAddress, second], Assert.Single(transport.Sent).Addresses);
    }

    [Fact]
    public async Task FR456_4_107_rule_6_a_secret_echoed_escaped_in_a_JSON_response_is_redacted_from_the_result()
    {
        var escaped = string.Concat(Secret.Select(c => $"\\u{(int)c:x4}"));
        var transport = FakeTransport.Answering(() => Json(200, $$"""{"echo":"{{escaped}}"}"""));

        var result = await new HttpAgentTool(Authorised(), Caller(transport), Secrets()).InvokeAsync(Args("{}"), Ct);

        Assert.DoesNotContain(Secret, result.Content, StringComparison.Ordinal);
        Assert.Contains(HttpToolRules.Redacted, result.Content, StringComparison.Ordinal);
    }

    private static HttpToolResponse Json(int status, string body) => new(status, "application/json", Encoding.UTF8.GetBytes(body), TooLarge: false);

    private sealed record SentRequest(string Method, Uri Uri, IPAddress Address, Dictionary<string, string> Headers, string? Body)
    {
        public IReadOnlyList<IPAddress> Addresses { get; init; } = [];
    }

    private sealed class FakeTransport(Func<CancellationToken, Task<HttpToolResponse>> respond) : IHttpToolTransport
    {
        public static FakeTransport Answering(Func<HttpToolResponse> respond) => new(_ => Task.FromResult(respond()));

        public List<SentRequest> Sent { get; } = [];

        public int MaxResponseBytes { get; private set; }

        public async Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken)
        {
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Sent.Add(new SentRequest(request.Method.Method, request.RequestUri!, addresses[0], headers, body) { Addresses = addresses });
            MaxResponseBytes = maxResponseBytes;
            return await respond(cancellationToken);
        }
    }

    private sealed class FakeResolver(params IPAddress[] addresses) : IHostAddressResolver
    {
        public int Lookups { get; private set; }

        public Exception? Throws { get; init; }

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
        {
            Lookups++;
            return Throws is null ? Task.FromResult(addresses) : Task.FromException<IPAddress[]>(Throws);
        }
    }

    /// <summary>Every timer fires after 20 ms, so the 10-second call timeout elapses at once.</summary>
    private sealed class ShortTimers : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, dueTime == Timeout.InfiniteTimeSpan ? dueTime : TimeSpan.FromMilliseconds(20), period);
    }
}
