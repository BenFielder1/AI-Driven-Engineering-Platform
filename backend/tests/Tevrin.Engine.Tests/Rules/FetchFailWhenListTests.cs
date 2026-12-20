using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-620 (1.1.0): a data source's <c>fail_when</c> is one <c>{ when, message, error? }</c> or a list of 1 to 5 of them,
/// checked in order after the requests; the first that holds fails the stage with its own message and error. The single
/// form keeps its meaning (a list of one). Run against an in-process fake transport.
/// </summary>
public sealed class FetchFailWhenListTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DataSourceSecrets NoSecrets = new(
        (_, _) => Task.FromResult<IReadOnlyDictionary<string, PackSecretValue>>(new Dictionary<string, PackSecretValue>()), ConfirmHosts: true);

    private const string ListYaml = """
        key: market
        type: fetch
        base: https://gamma.acme.test
        requests:
          - name: found
            path: /markets/rain
        fail_when:
          - when: 'found.slug == null'
            message: "the answer has no slug"
          - when: 'found.closed == true'
            message: "{found.slug} has closed"
            error: not_found
          - when: 'found.closed == null'
            message: "{found.slug} has no closed flag"
            error: unavailable
        """;

    private static JsonElement NoInputs()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static Task<DataSourceResult> RunAsync(FetchRule rule, string body)
    {
        var transport = new FetchRuleTests.FakeTransport((_, _) =>
            Task.FromResult(new HttpToolResponse(200, "application/json", Encoding.UTF8.GetBytes(body), false)));
        var runner = new DataSourceRunner(new FetchRuleTests.FakeResolver(ComputeFetchFixtures.PublicAddress), transport,
            Options.Create(new HttpToolOptions()), TimeProvider.System, NullLogger<DataSourceRunner>.Instance);
        return runner.RunAsync(rule, NoInputs(), null, NoSecrets, Ct);
    }

    private static RuleParseResult ParseJson(string json) => RuleParser.Parse("s", UserPackRuleType.Fetch, json);

    [Fact]
    public void FR620_fail_when_may_be_a_list_kept_in_order()
    {
        var rule = ComputeRuleTests.Parse<FetchRule>(ListYaml);

        Assert.Equal(["fail_when[0]", "fail_when[1]", "fail_when[2]"], rule.FailWhen.Select(f => f.At));
        Assert.Equal([FetchFailure.Unavailable, FetchFailure.NotFound, FetchFailure.Unavailable], rule.FailWhen.Select(f => f.Error));
    }

    [Fact]
    public async Task FR620_the_first_fail_when_that_holds_fails_the_stage()
    {
        var rule = ComputeRuleTests.Parse<FetchRule>(ListYaml);

        // Both the first and the second hold: the first wins.
        var first = await RunAsync(rule, """{ "closed": true }""");
        var second = await RunAsync(rule, """{ "slug": "rain", "closed": true }""");
        var passes = await RunAsync(rule, """{ "slug": "rain", "closed": false }""");

        Assert.Equal((DataSourceOutcome.Unavailable, EngineErrorCodes.FetchUnavailable, "the answer has no slug"), (first.Outcome, first.ErrorCode, first.Message));
        Assert.Equal((DataSourceOutcome.NotFound, EngineErrorCodes.FetchNotFound, "rain has closed"), (second.Outcome, second.ErrorCode, second.Message));
        Assert.Equal(DataSourceOutcome.Completed, passes.Outcome);
    }

    [Theory]
    [InlineData("not_found", DataSourceOutcome.NotFound, EngineErrorCodes.FetchNotFound)]
    [InlineData("unavailable", DataSourceOutcome.Unavailable, EngineErrorCodes.FetchUnavailable)]
    [InlineData(null, DataSourceOutcome.Unavailable, EngineErrorCodes.FetchUnavailable)]
    public async Task FR620_each_error_value_gives_its_stage_error(string? error, DataSourceOutcome outcome, string code)
    {
        var entry = error is null ? "{ when: 'true', message: x }" : $"{{ when: 'true', message: x, error: {error} }}";
        var list = ComputeRuleTests.Parse<FetchRule>(ListYaml[..ListYaml.IndexOf("fail_when:", StringComparison.Ordinal)] + $"fail_when: [{entry}]\n");
        var single = ComputeRuleTests.Parse<FetchRule>(ListYaml[..ListYaml.IndexOf("fail_when:", StringComparison.Ordinal)] + $"fail_when: {entry}\n");

        var fromList = await RunAsync(list, "{}");
        var fromSingle = await RunAsync(single, "{}");

        Assert.Equal((outcome, code, "x"), (fromList.Outcome, fromList.ErrorCode, fromList.Message));
        Assert.Equal((outcome, code, "x"), (fromSingle.Outcome, fromSingle.ErrorCode, fromSingle.Message));
    }

    [Fact]
    public void FR620_the_single_form_is_unchanged()
    {
        var parsed = ParseJson("""
            { "base": "https://a.test", "requests": [{ "name": "r", "path": "/x" }], "fail_when": { "when": "r.gone", "message": "gone", "error": "not_found" } }
            """);

        var rule = Assert.IsType<FetchRule>(parsed.Rule);
        var only = Assert.Single(rule.FailWhen);
        Assert.Equal(("fail_when", FetchFailure.NotFound, "fail_when.when"), (only.At, only.Error, only.When.Path));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{ "when": "true", "message": "a" }, { "when": "true", "message": "b" }, { "when": "true", "message": "c" }, { "when": "true", "message": "d" }, { "when": "true", "message": "e" }, { "when": "true", "message": "f" }]""")]
    public void FR620_an_empty_list_or_more_than_5_is_refused(string failWhen)
    {
        var parsed = ParseJson($$"""{ "base": "https://a.test", "requests": [{ "name": "r", "path": "/x" }], "fail_when": {{failWhen}} }""");

        Assert.Null(parsed.Rule);
        Assert.Contains(parsed.Diagnostics, d => d.Path == "fail_when");
    }

    [Fact]
    public void FR620_each_entry_is_checked_as_the_single_form_is()
    {
        var parsed = ParseJson("""
            { "base": "https://a.test", "requests": [{ "name": "r", "path": "/x" }],
              "fail_when": [{ "when": "true", "message": "ok" }, { "error": "gone", "extra": 1 }, "text"] }
            """);

        Assert.Null(parsed.Rule);
        Assert.Contains(parsed.Diagnostics, d => d.Path == "fail_when[1].when");
        Assert.Contains(parsed.Diagnostics, d => d.Path == "fail_when[1].message");
        Assert.Contains(parsed.Diagnostics, d => d.Path == "fail_when[1].error");
        Assert.Contains(parsed.Diagnostics, d => d.Path == "fail_when[1].extra");
        Assert.Contains(parsed.Diagnostics, d => d.Path == "fail_when[2]");
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Path.StartsWith("fail_when[0]", StringComparison.Ordinal));
    }
}
