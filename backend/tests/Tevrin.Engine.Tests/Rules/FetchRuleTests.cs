using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>Data source rules for the FR-516 and FR-517 tests.</summary>
internal static class ComputeFetchFixtures
{
    public static readonly IPAddress PublicAddress = IPAddress.Parse("93.184.216.34");

    /// <summary>A two-request data source on <c>https://api.acme.test</c>: the market by slug (404 is "not found"), then its
    /// price by the id the first response gave, with a secret bearer header.</summary>
    public static string FetchYaml(string key = "market") => $$"""
        key: {{key}}
        type: fetch
        inputs:
          question: { artifact: question }
        base: https://api.acme.test
        requests:
          - name: market
            path: /markets/{slug}
            params: { slug: question.slug }
            headers: { Authorization: 'secret("TOKEN")', X-Client: tevrin }
            not_found: [404]
          - name: price
            path: /prices/{id}
            params: { id: market.id }
        shape:
          id: market.id
          price: price.value
        """;

    public static FetchRule Fetch(string key = "market", RuleOrigin origin = RuleOrigin.User) => ComputeRuleTests.Parse<FetchRule>(FetchYaml(key), origin);
}

/// <summary>
/// FR-516, FR-517 (1.0.0 M95, §4.107, §4.120): data sources against an in-process fake transport and resolver: the address is
/// checked before any request, a listed status is <c>FETCH_NOT_FOUND</c>, timeouts retry twice then
/// <c>FETCH_UNAVAILABLE</c>, requests chain on earlier responses, secret headers are sent but recorded redacted; official
/// secrets come from configuration and official error codes replace the generic ones; a user pack may not set them.
/// </summary>
public sealed class FetchRuleTests
{
    private const string Secret = "tok-123-secret";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Inputs(string slug = "will-it-rain")
    {
        using var document = JsonDocument.Parse($$"""{ "question": { "slug": "{{slug}}" } }""");
        return document.RootElement.Clone();
    }

    private static DataSourceRunner Runner(FakeTransport transport, FakeResolver? resolver = null, TimeProvider? time = null) =>
        new(resolver ?? new FakeResolver(ComputeFetchFixtures.PublicAddress), transport, Options.Create(new HttpToolOptions()), time ?? TimeProvider.System, NullLogger<DataSourceRunner>.Instance);

    private static DataSourceSecrets UserSecrets(params string[] confirmedHosts) => new(
        (names, _) => Task.FromResult<IReadOnlyDictionary<string, PackSecretValue>>(
            names.Where(n => n == "TOKEN").ToDictionary(n => n, _ => new PackSecretValue(Secret, confirmedHosts), StringComparer.Ordinal)),
        ConfirmHosts: true);

    private static HttpToolResponse Json(int status, string body) => new(status, "application/json", Encoding.UTF8.GetBytes(body), false);

    private static FakeTransport Chained() => new((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
    {
        "/markets/will-it-rain" => Json(200, """{ "id": "m 7", "name": "Rain" }"""),
        "/prices/m%207" => Json(200, """{ "value": 0.42 }"""),
        _ => Json(404, "{}"),
    }));

    [Fact]
    public async Task FR516_requests_chain_on_earlier_responses_and_the_shape_is_the_output()
    {
        var transport = Chained();

        var result = await Runner(transport).RunAsync(ComputeFetchFixtures.Fetch(), Inputs(), null, UserSecrets("api.acme.test"), Ct);

        Assert.True(result.Outcome == DataSourceOutcome.Completed, result.Message);
        Assert.Equal(["/markets/will-it-rain", "/prices/m%207"], transport.Sent.Select(s => s.Uri.AbsolutePath));
        using var output = JsonDocument.Parse(result.Output!);
        Assert.Equal(("m 7", 0.42m), (output.RootElement.GetProperty("id").GetString(), output.RootElement.GetProperty("price").GetDecimal()));
        Assert.All(transport.Sent, s => Assert.Equal(ComputeFetchFixtures.PublicAddress, s.Address));
    }

    [Fact]
    public async Task FR516_a_secret_header_is_sent_but_recorded_redacted()
    {
        var transport = Chained();

        var result = await Runner(transport).RunAsync(ComputeFetchFixtures.Fetch(), Inputs(), null, UserSecrets("api.acme.test"), Ct);

        Assert.Equal(Secret, transport.Sent[0].Headers["Authorization"]);
        Assert.Equal(HttpToolRules.Redacted, result.Calls[0].Headers["Authorization"]);
        Assert.Equal("tevrin", result.Calls[0].Headers["X-Client"]);
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR516_4_122_a_secret_not_confirmed_for_the_host_is_SECRET_REQUIRED_with_no_request()
    {
        var transport = Chained();

        var result = await Runner(transport).RunAsync(ComputeFetchFixtures.Fetch(), Inputs(), null, UserSecrets("elsewhere.test"), Ct);

        Assert.Equal((DataSourceOutcome.SecretRequired, EngineErrorCodes.SecretRequired), (result.Outcome, result.ErrorCode));
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR516_4_107_an_address_that_isnt_public_is_TOOL_CALL_BLOCKED_and_nothing_is_sent()
    {
        var transport = Chained();

        var result = await Runner(transport, new FakeResolver(IPAddress.Parse("10.0.0.5")))
            .RunAsync(ComputeFetchFixtures.Fetch(), Inputs(), null, UserSecrets("api.acme.test"), Ct);

        Assert.Equal((DataSourceOutcome.Blocked, EngineErrorCodes.ToolCallBlocked), (result.Outcome, result.ErrorCode));
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR516_a_listed_not_found_status_is_FETCH_NOT_FOUND()
    {
        var transport = Chained();

        var result = await Runner(transport).RunAsync(ComputeFetchFixtures.Fetch(), Inputs("no-such-market"), null, UserSecrets("api.acme.test"), Ct);

        Assert.Equal((DataSourceOutcome.NotFound, EngineErrorCodes.FetchNotFound), (result.Outcome, result.ErrorCode));
        Assert.Single(transport.Sent);
    }

    [Fact]
    public async Task FR516_three_timeouts_are_FETCH_UNAVAILABLE_after_two_retries()
    {
        var transport = new FakeTransport(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Json(200, "{}");
        });

        var result = await Runner(transport, time: new ShortTimers()).RunAsync(ComputeFetchFixtures.Fetch(), Inputs(), null, UserSecrets("api.acme.test"), Ct);

        Assert.Equal((DataSourceOutcome.Unavailable, EngineErrorCodes.FetchUnavailable), (result.Outcome, result.ErrorCode));
        Assert.Equal(3, transport.Sent.Count);
        Assert.Equal(3, result.Calls[0].Attempts);
    }

    [Fact]
    public async Task FR516_a_5xx_is_retried_and_a_response_that_isnt_JSON_or_is_too_large_is_FETCH_UNAVAILABLE()
    {
        var calls = 0;
        var flaky = new FakeTransport((_, _) => Task.FromResult(++calls < 3 ? Json(503, "{}") : Json(200, """{ "id": "x" }""")));
        var html = new FakeTransport((_, _) => Task.FromResult(Json(200, "<html>")));
        var large = new FakeTransport((_, _) => Task.FromResult(new HttpToolResponse(200, "application/json", [], TooLarge: true)));
        var single = ComputeRuleTests.Parse<FetchRule>("key: one\ntype: fetch\nbase: https://api.acme.test\nrequests:\n  - { name: market, path: /m }\n");

        var retried = await Runner(flaky).RunAsync(single, default, null, UserSecrets(), Ct);
        var notJson = await Runner(html).RunAsync(single, default, null, UserSecrets(), Ct);
        var tooLarge = await Runner(large).RunAsync(single, default, null, UserSecrets(), Ct);

        Assert.Equal((DataSourceOutcome.Completed, 3), (retried.Outcome, flaky.Sent.Count));
        Assert.Equal(EngineErrorCodes.FetchUnavailable, notJson.ErrorCode);
        Assert.Equal(EngineErrorCodes.FetchUnavailable, tooLarge.ErrorCode);
        Assert.Equal(DataSourceRunner.MaxResponseBytes, large.MaxResponseBytes);
    }

    [Fact]
    public void FR516_a_user_data_source_has_a_fixed_https_base_and_at_most_three_requests()
    {
        var plain = RuleParser.Parse("x", UserPackRuleType.Fetch, """{ "base": "http://api.acme.test", "requests": [{ "name": "a", "path": "/a" }] }""");
        var secretBase = RuleParser.Parse("x", UserPackRuleType.Fetch, """{ "base": "secret(\"BASE\")", "requests": [{ "name": "a", "path": "/a" }] }""");
        var four = RuleParser.Parse("x", UserPackRuleType.Fetch,
            """{ "base": "https://api.acme.test", "requests": [{ "name": "a", "path": "/a" }, { "name": "b", "path": "/b" }, { "name": "c", "path": "/c" }, { "name": "d", "path": "/d" }] }""");

        Assert.Contains(plain.Diagnostics, d => d.Path == "base");
        Assert.Contains(secretBase.Diagnostics, d => d.Path == "base" && d.Code == DefinitionErrorCodes.UserPackField);
        Assert.Contains(four.Diagnostics, d => d.Path == "requests");
    }

    // ---- FR-517: official secrets and error codes ----

    private const string OfficialYaml = """
        key: market
        type: fetch
        inputs:
          question: { artifact: question }
        base: secret("BASE_URL")
        requests:
          - name: market
            path: /markets/{slug}
            params: { slug: question.slug }
            not_found: [404]
        error_codes: { not_found: MARKET_DATA_NOT_FOUND, unavailable: MARKET_DATA_UNAVAILABLE }
        """;

    [Fact]
    public void FR517_a_user_pack_may_not_set_error_codes()
    {
        var parsed = RuleParser.Parse("x", UserPackRuleType.Fetch,
            """{ "base": "https://api.acme.test", "requests": [{ "name": "a", "path": "/a" }], "error_codes": { "not_found": "MY_CODE" } }""");

        var problem = Assert.Single(parsed.Diagnostics);
        Assert.Equal(("error_codes", DefinitionErrorCodes.UserPackField), (problem.Path, problem.Code));
    }

    [Fact]
    public async Task FR517_an_official_data_source_maps_not_found_to_its_own_code_with_its_base_from_configuration()
    {
        var rule = ComputeRuleTests.Parse<FetchRule>(OfficialYaml, RuleOrigin.Official);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [OfficialPackSecrets.KeyOf("forecasting", "BASE_URL")] = "https://gamma.acme.test" })
            .Build();
        var secrets = new OfficialPackSecrets([], configuration);
        var transport = new FakeTransport((_, _) => Task.FromResult(Json(404, "{}")));

        var result = await Runner(transport).RunAsync(rule, Inputs("unknown"), null, new DataSourceSecrets(secrets.LookupFor("forecasting"), ConfirmHosts: false), Ct);

        Assert.Equal((DataSourceOutcome.NotFound, "MARKET_DATA_NOT_FOUND"), (result.Outcome, result.ErrorCode));
        Assert.Equal("gamma.acme.test", Assert.Single(transport.Sent).Uri.Host);
    }

    [Fact]
    public void FR517_official_secrets_prefer_Packs_Official_then_the_existing_setting_then_its_default()
    {
        var fallbacks = new[]
        {
            new OfficialSecretFallback("forecasting", "BASE_URL", "MarketData:Polymarket:BaseUrl", "https://gamma-api.polymarket.com"),
            new OfficialSecretFallback("markets", "ALPACA_KEY_ID", "MarketData:Alpaca:KeyId"),
        };
        OfficialPackSecrets With(Dictionary<string, string?> values) => new(fallbacks, new ConfigurationBuilder().AddInMemoryCollection(values).Build());

        Assert.Equal("https://gamma-api.polymarket.com", With([]).Get("forecasting", "BASE_URL"));
        Assert.Equal("https://p.test", With(new() { ["MarketData:Polymarket:BaseUrl"] = "https://p.test" }).Get("forecasting", "BASE_URL"));
        Assert.Equal("https://o.test", With(new() { ["MarketData:Polymarket:BaseUrl"] = "https://p.test", ["Packs:Official:forecasting:Secrets:BASE_URL"] = "https://o.test" })
            .Get("forecasting", "BASE_URL"));
        Assert.Null(With([]).Get("markets", "ALPACA_KEY_ID"));
        Assert.Equal("kid", With(new() { ["MarketData:Alpaca:KeyId"] = "kid" }).Get("markets", "ALPACA_KEY_ID"));
    }

    [Fact]
    public async Task FR517_an_official_secret_with_no_value_is_its_unavailable_code_with_no_request()
    {
        var rule = ComputeRuleTests.Parse<FetchRule>(OfficialYaml, RuleOrigin.Official);
        var transport = Chained();

        var result = await Runner(transport).RunAsync(rule, Inputs(), null, new DataSourceSecrets(new OfficialPackSecrets([]).LookupFor("forecasting"), false), Ct);

        Assert.Equal("MARKET_DATA_UNAVAILABLE", result.ErrorCode);
        Assert.Empty(transport.Sent);
    }

    // ---- review fixes: redaction, header names, dot segments, official secrets, secret uses ----

    [Fact]
    public async Task FR516_a_secret_a_response_echoes_is_redacted_from_the_output_and_the_trace()
    {
        var escaped = string.Concat(Secret.Select(c => $"\\u{(int)c:x4}"));
        var echo = new FakeTransport((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath.StartsWith("/markets", StringComparison.Ordinal)
            ? Json(200, $$"""{ "id": "{{Secret}}", "token": "{{escaped}}" }""")
            : Json(200, $$"""{ "value": "{{escaped}}" }""")));

        var result = await Runner(echo).RunAsync(ComputeFetchFixtures.Fetch(), Inputs(), null, UserSecrets("api.acme.test"), Ct, new RuleEvaluationOptions { Trace = true });

        Assert.True(result.Outcome == DataSourceOutcome.Completed, result.Message);
        Assert.DoesNotContain(Secret, result.Output!, StringComparison.Ordinal);
        Assert.Contains(SecretRedaction.Mask, result.Output!, StringComparison.Ordinal);
        Assert.NotEmpty(result.Trace);
        Assert.All(result.Trace, t => Assert.DoesNotContain(Secret, t.Value?.ToJsonString() ?? string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void FR516_header_names_are_unique_ignoring_case()
    {
        var parsed = RuleParser.Parse("x", UserPackRuleType.Fetch,
            """{ "base": "https://api.acme.test", "requests": [{ "name": "a", "path": "/a", "headers": { "X-One": "a", "x-one": "b" } }] }""");

        var problem = Assert.Single(parsed.Diagnostics);
        Assert.Equal((DefinitionErrorCodes.Parse, "requests[0].headers.x-one"), (problem.Code, problem.Path));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public async Task FR516_a_param_of_dot_or_dot_dot_is_refused_with_no_request(string slug)
    {
        var transport = Chained();

        var result = await Runner(transport).RunAsync(ComputeFetchFixtures.Fetch(), Inputs(slug), null, UserSecrets("api.acme.test"), Ct);

        Assert.Equal((DataSourceOutcome.Refused, EngineErrorCodes.Validation), (result.Outcome, result.ErrorCode));
        Assert.Contains("can't take", result.Message, StringComparison.Ordinal);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR516_a_filled_URL_that_is_too_long_is_refused_with_its_own_message()
    {
        var transport = Chained();

        var result = await Runner(transport).RunAsync(ComputeFetchFixtures.Fetch(), Inputs(new string('a', 2100)), null, UserSecrets("api.acme.test"), Ct);

        Assert.Equal(DataSourceOutcome.Refused, result.Outcome);
        Assert.Contains("at most 2000 are allowed", result.Message, StringComparison.Ordinal);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public async Task FR517_a_secret_base_at_a_private_address_is_TOOL_CALL_BLOCKED_and_an_unset_official_secret_maps_to_unavailable()
    {
        var rule = ComputeRuleTests.Parse<FetchRule>(OfficialYaml, RuleOrigin.Official);
        var transport = Chained();
        OfficialPackSecrets With(string? value) => new([], new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [OfficialPackSecrets.KeyOf("forecasting", "BASE_URL")] = value }).Build());

        var blocked = await Runner(transport).RunAsync(rule, Inputs(), null, new DataSourceSecrets(With("https://10.0.0.5").LookupFor("forecasting"), false), Ct);
        var unset = await Runner(transport).RunAsync(rule, Inputs(), null, new DataSourceSecrets(With(null).LookupFor("forecasting"), false), Ct);

        Assert.Equal(EngineErrorCodes.ToolCallBlocked, blocked.ErrorCode);
        Assert.Equal("MARKET_DATA_UNAVAILABLE", unset.ErrorCode);
        Assert.Empty(transport.Sent);
    }

    [Fact]
    public void FR517_an_asset_URL_that_isnt_the_paper_API_counts_as_unset()
    {
        var fallback = new OfficialSecretFallback("markets", "ASSET_BASE_URL", "MarketData:Alpaca:AssetBaseUrl", "https://paper-api.alpaca.markets")
        {
            Accepts = url => string.Equals(url.TrimEnd('/'), "https://paper-api.alpaca.markets", StringComparison.OrdinalIgnoreCase),
        };
        OfficialPackSecrets With(string key, string value) => new([fallback], new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build());

        Assert.Null(With(OfficialPackSecrets.KeyOf("markets", "ASSET_BASE_URL"), "https://api.alpaca.markets").Get("markets", "ASSET_BASE_URL"));
        Assert.Null(With("MarketData:Alpaca:AssetBaseUrl", "https://api.alpaca.markets").Get("markets", "ASSET_BASE_URL"));
        Assert.Equal("https://paper-api.alpaca.markets/", With("MarketData:Alpaca:AssetBaseUrl", "https://paper-api.alpaca.markets/").Get("markets", "ASSET_BASE_URL"));
    }

    [Fact]
    public void FR516_4_122_a_data_source_is_a_use_of_its_secrets_with_its_fixed_host()
    {
        var rule = new UserPackRule("market", UserPackRuleType.Fetch, "Market", PackYamlJson(ComputeFetchFixtures.FetchYaml()));

        var uses = PackSecretUses.Of([], [rule]);

        Assert.Equal(["TOKEN"], PackSecretUses.Names(uses));
        Assert.Equal(["market"], PackSecretUses.UsedBy(uses, "TOKEN"));
        Assert.Equal(["api.acme.test"], PackSecretHosts.HostsUsing(uses, "TOKEN"));
        Assert.Equal(["api.acme.test"], PackSecretHosts.Unconfirmed(uses, "TOKEN", ["other.test"]));
    }

    [Fact]
    public void FR516_readiness_flags_a_data_source_secret_with_no_value()
    {
        var content = new UserPackContent { Rules = [new UserPackRule("market", UserPackRuleType.Fetch, "Market", PackYamlJson(ComputeFetchFixtures.FetchYaml()))] };

        var readiness = Runtime.Packs.UserPackReadiness.Of(content, [], OfficialPackNames.Empty, Ct);

        Assert.Equal(["TOKEN"], readiness.MissingSecrets);
        Assert.False(readiness.CanPublish);
    }

    private static string PackYamlJson(string yaml)
    {
        var (json, problem) = Runtime.Packs.PackYaml.Read(yaml);
        Assert.Null(problem);
        return RuleDefinitionForm.Normalise(UserPackRuleType.Fetch, json!.Value.GetRawText());
    }

    // ---- fakes ----

    internal sealed record SentRequest(Uri Uri, IPAddress Address, IReadOnlyDictionary<string, string> Headers);

    internal sealed class FakeTransport(Func<HttpRequestMessage, CancellationToken, Task<HttpToolResponse>> respond) : IHttpToolTransport
    {
        public List<SentRequest> Sent { get; } = [];

        public int MaxResponseBytes { get; private set; }

        public Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken)
        {
            Sent.Add(new SentRequest(request.RequestUri!, addresses[0], request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase)));
            MaxResponseBytes = maxResponseBytes;
            return respond(request, cancellationToken);
        }
    }

    internal sealed class FakeResolver(params IPAddress[] addresses) : IHostAddressResolver
    {
        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) => Task.FromResult(addresses);
    }

    /// <summary>Every timer fires after 20 ms, so the 10-second timeout elapses at once.</summary>
    private sealed class ShortTimers : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            System.CreateTimer(callback, state, dueTime == Timeout.InfiniteTimeSpan ? dueTime : TimeSpan.FromMilliseconds(20), period);
    }
}
