using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Engine.Runtime.Tools;
using static Tevrin.Engine.Tests.Formulas.FormulaTestHelpers;
using static Tevrin.Engine.Tests.Rules.RuleTestHelpers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-619 (1.1.0 M129, §4.130): the "Uses" additions open to user packs. Every row of §4.130's new function table verbatim
/// (<c>week_start</c>, <c>group_by</c>, <c>equals_ignore_case</c>, <c>numbers_grounded</c> quoting the number as written);
/// the check rule's 1,000,000-step budget shared by its checks; the parse error input; and data sources with a fallback
/// request, <c>fail_when</c> and several fixed hosts, against an in-process fake transport.
/// </summary>
public sealed class RuleUsesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- §4.130 function table ----

    [Fact]
    public void FR619_4_130_week_start_is_the_Monday() =>
        Assert.Equal("\"2026-12-14\"", Json("week_start(\"2026-12-16\")"));

    [Fact]
    public void FR619_week_start_of_a_Monday_and_a_Sunday_and_null()
    {
        Assert.Equal("\"2026-12-14\"", Json("week_start(\"2026-12-14\")"));
        Assert.Equal("\"2026-12-14\"", Json("week_start(\"2026-12-20\")"));
        Assert.Equal("null", Json("week_start(null)"));
    }

    [Fact]
    public void FR619_4_130_group_by_groups_in_first_appearance_order() =>
        Assert.Equal(
            """{"a":[{"k":"a","v":1},{"k":"a","v":3}],"b":[{"k":"b","v":2}]}""",
            Json("""group_by([{"k":"a","v":1},{"k":"b","v":2},{"k":"a","v":3}], "k")"""));

    [Fact]
    public void FR619_group_by_skips_items_without_the_key_and_a_non_map_is_an_error()
    {
        Assert.Equal("""{"1":[{"k":1}]}""", Json("""group_by([{"k":1},{"x":2},{"k":null}], "k")"""));
        Assert.Equal(FormulaErrorCodes.Eval, ErrorCode("group_by([1], \"k\")"));
    }

    [Fact]
    public void FR619_4_130_equals_ignore_case_is_ordinal()
    {
        Assert.Equal("false", Json("equals_ignore_case(\"Straße\", \"STRASSE\")"));
        Assert.Equal("true", Json("equals_ignore_case(\"Rust\", \"RUST\")"));
    }

    [Fact]
    public void FR619_4_130_numbers_grounded_quotes_the_number_as_written()
    {
        const string Check = "  - { id: G1, kind: numbers_grounded, over: doc.lines, as: l, text: l.text, sources: '[40]', as_written: true, message: \"{value}\" }\n";

        var found = Findings(Rule(Checks(Check)), ("doc", """{ "lines": [{ "text": "Cut costs by 45%" }] }"""), ("notes", "null"));

        Assert.Equal(["G1: 45%"], found);
    }

    [Fact]
    public void FR619_numbers_grounded_without_as_written_keeps_the_digits()
    {
        const string Check = "  - { id: G1, kind: numbers_grounded, over: doc.lines, as: l, text: l.text, sources: '[40]', message: \"{value}\" }\n";

        Assert.Equal(["G1: 45"], Findings(Rule(Checks(Check)), ("doc", """{ "lines": [{ "text": "Cut costs by 45%" }] }"""), ("notes", "null")));
    }

    // ---- check rule step budget ----

    private static string Heavy(int checks) => string.Concat(Enumerable.Range(1, checks).Select(i =>
        $"  - {{ id: H{i}, kind: require, that: 'size(range(10000).filter(i, i >= 0 && i < 10000 && i != 0.5)) == 0', message: \"heavy\" }}\n"));

    [Fact]
    public void FR619_a_check_rule_has_1000000_steps_shared_by_its_checks()
    {
        // Two heavy checks: past the old 100,000 steps per rule, inside 1,000,000.
        var within = Run(Rule(Checks(Heavy(2))), ("doc", "{}"), ("notes", "null"));
        // Twenty: past 1,000,000 together, though each alone is well inside it.
        var over = Run(Rule(Checks(Heavy(20))), ("doc", "{}"), ("notes", "null"));

        Assert.Null(within.Error);
        Assert.Equal(2, within.Findings.Count);
        Assert.InRange(within.Steps, FormulaLimits.MaxSteps + 1, FormulaLimits.MaxCheckRuleSteps);
        Assert.True(over.LimitHit);
        Assert.Equal(1_000_000, FormulaLimits.MaxCheckRuleSteps);
    }

    // ---- parse error input ----

    [Fact]
    public void FR619_parse_error_input_is_null_or_why_the_artifact_isnt_a_JSON_object()
    {
        Assert.Null(DeclaredInputValues.ParseProblem("fit", """{ "a": 1 }"""));
        Assert.Null(DeclaredInputValues.ParseProblem("fit", null));
        Assert.Equal("fit is empty.", DeclaredInputValues.ParseProblem("fit", "  "));
        Assert.Equal("fit is not a JSON object.", DeclaredInputValues.ParseProblem("fit", "[1]"));
        Assert.StartsWith("fit is not valid JSON: ", DeclaredInputValues.ParseProblem("fit", "{ nope"), StringComparison.Ordinal);
    }

    [Fact]
    public void FR619_a_rule_reads_a_parse_error_input()
    {
        var rule = Rule("""
            key: fit-evidence
            type: check
            inputs:
              problem: { parse_error: fit }
            checks:
              - { id: P1, kind: require, that: 'problem == null', message: "{problem}" }
            """.Replace("{problem}", "fit can't be read", StringComparison.Ordinal));
        var input = Assert.Single(rule.Inputs!.Entries);

        Assert.Equal((DeclaredInputKind.ParseError, "fit"), (input.Kind, input.Artifact));
        Assert.Empty(Findings(rule, ("problem", "null")));
        Assert.Equal(["P1: fit can't be read"], Findings(rule, ("problem", "\"fit is empty.\"")));
    }

    [Fact]
    public void FR619_the_parse_error_input_value_is_written_into_the_inputs()
    {
        var declared = new DeclaredInputs([new DeclaredInput("problem", DeclaredInputKind.ParseError) { Artifact = "fit" }]);

        var built = DeclaredInputValues.Build(declared, new Dictionary<string, InputData> { ["problem"] = new InputData.ParseFailure("fit is empty.") });

        Assert.True(built.IsSuccess);
        Assert.Equal("fit is empty.", built.Value.GetProperty("problem").GetString());
    }

    // ---- data sources: fallback, fail_when, several hosts ----

    private static JsonElement Inputs(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static HttpToolResponse Reply(int status, string body) => new(status, "application/json", Encoding.UTF8.GetBytes(body), false);

    private static DataSourceRunner Runner(FetchRuleTests.FakeTransport transport) =>
        new(new FetchRuleTests.FakeResolver(ComputeFetchFixtures.PublicAddress), transport, Options.Create(new HttpToolOptions()), TimeProvider.System,
            NullLogger<DataSourceRunner>.Instance);

    private static readonly DataSourceSecrets NoSecrets = new(
        (_, _) => Task.FromResult<IReadOnlyDictionary<string, PackSecretValue>>(new Dictionary<string, PackSecretValue>()), ConfirmHosts: true);

    private const string SnapshotYaml = """
        key: snapshot
        type: fetch
        inputs:
          q: { artifact: question }
        base: https://gamma.acme.test
        requests:
          - name: market
            path: /markets/{slug}
            params: { slug: q.slug }
            not_found: [404]
            fallback:
              path: /events/{slug}
              params: { slug: q.slug }
              not_found: [404]
          - name: book
            base: https://clob.acme.test
            path: /book/{id}
            params: { id: market.id }
        fail_when:
          when: 'market.closed == true'
          message: "{q.slug} has closed"
          error: not_found
        shape:
          id: market.id
          bid: book.bid
        """;

    private static FetchRule Snapshot() => ComputeRuleTests.Parse<FetchRule>(SnapshotYaml);

    [Fact]
    public async Task FR619_a_not_found_request_sends_its_fallback_whose_answer_takes_its_name()
    {
        var transport = new FetchRuleTests.FakeTransport((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/events/rain" => Reply(200, """{ "id": "e1", "closed": false }"""),
            "/book/e1" => Reply(200, """{ "bid": 0.4 }"""),
            _ => Reply(404, "{}"),
        }));

        var result = await Runner(transport).RunAsync(Snapshot(), Inputs("""{ "q": { "slug": "rain" } }"""), null, NoSecrets, Ct);

        Assert.True(result.Outcome == DataSourceOutcome.Completed, result.Message);
        Assert.Equal(["gamma.acme.test/markets/rain", "gamma.acme.test/events/rain", "clob.acme.test/book/e1"], transport.Sent.Select(s => s.Uri.Host + s.Uri.AbsolutePath));
        Assert.Equal("""{"id":"e1","bid":0.4}""", JsonSerializer.Serialize(JsonDocument.Parse(result.Output!).RootElement));
    }

    [Fact]
    public async Task FR619_a_fallback_that_finds_nothing_is_FETCH_NOT_FOUND()
    {
        var transport = new FetchRuleTests.FakeTransport((_, _) => Task.FromResult(Reply(404, "{}")));

        var result = await Runner(transport).RunAsync(Snapshot(), Inputs("""{ "q": { "slug": "rain" } }"""), null, NoSecrets, Ct);

        Assert.Equal((DataSourceOutcome.NotFound, EngineErrorCodes.FetchNotFound), (result.Outcome, result.ErrorCode));
        Assert.Equal(2, transport.Sent.Count);
    }

    [Fact]
    public async Task FR619_fail_when_fails_the_stage_with_its_message_and_error()
    {
        var transport = new FetchRuleTests.FakeTransport((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath switch
        {
            "/markets/rain" => Reply(200, """{ "id": "m1", "closed": true }"""),
            _ => Reply(200, """{ "bid": 0.4 }"""),
        }));

        var result = await Runner(transport).RunAsync(Snapshot(), Inputs("""{ "q": { "slug": "rain" } }"""), null, NoSecrets, Ct);

        Assert.Equal((DataSourceOutcome.NotFound, EngineErrorCodes.FetchNotFound, "rain has closed"), (result.Outcome, result.ErrorCode, result.Message));
    }

    [Fact]
    public async Task FR619_fail_when_defaults_to_FETCH_UNAVAILABLE()
    {
        var rule = ComputeRuleTests.Parse<FetchRule>(
            string.Join('\n', SnapshotYaml.Split('\n').Where(l => l.Trim() != "error: not_found")));
        var transport = new FetchRuleTests.FakeTransport((_, _) => Task.FromResult(Reply(200, """{ "id": "m1", "closed": true, "bid": 1 }""")));

        var result = await Runner(transport).RunAsync(rule, Inputs("""{ "q": { "slug": "rain" } }"""), null, NoSecrets, Ct);

        Assert.Equal((DataSourceOutcome.Unavailable, EngineErrorCodes.FetchUnavailable), (result.Outcome, result.ErrorCode));
    }

    [Fact]
    public void FR619_one_data_source_reaches_several_fixed_hosts()
    {
        var rule = Snapshot();

        Assert.Equal(["gamma.acme.test", "clob.acme.test"], rule.Hosts.Select(h => h.Host));
        Assert.Equal("https://clob.acme.test", rule.BaseOf(rule.Requests[1]).Url);
    }

    [Fact]
    public void FR619_a_fallback_without_a_base_goes_where_its_request_goes()
    {
        var rule = ComputeRuleTests.Parse<FetchRule>(SnapshotYaml.Replace(
            "  - name: market\n    path: /markets/{slug}",
            "  - name: market\n    base: https://other.acme.test\n    path: /markets/{slug}",
            StringComparison.Ordinal));

        Assert.Equal("https://other.acme.test", rule.BaseOf(rule.Requests[0].Fallback!).Url);
        Assert.Equal("https://gamma.acme.test", rule.BaseOf(Snapshot().Requests[0].Fallback!).Url);
    }

    [Fact]
    public void FR619_a_request_base_must_be_a_fixed_https_host_in_a_user_pack()
    {
        var parsed = RuleParser.Parse("snapshot", UserPackRuleType.Fetch, """
            { "base": "https://a.test", "requests": [{ "name": "r", "path": "/x", "base": "secret(\"KEY\")" }] }
            """);

        Assert.Contains(parsed.Diagnostics, d => d.Path == "requests[0].base");
    }

    [Fact]
    public void FR619_a_fallback_needs_not_found_statuses_and_fail_when_needs_when_and_message()
    {
        var noStatuses = RuleParser.Parse("s", UserPackRuleType.Fetch, """
            { "base": "https://a.test", "requests": [{ "name": "r", "path": "/x", "fallback": { "path": "/y" } }] }
            """);
        var badFailure = RuleParser.Parse("s", UserPackRuleType.Fetch, """
            { "base": "https://a.test", "requests": [{ "name": "r", "path": "/x" }], "fail_when": { "error": "gone" } }
            """);

        Assert.Contains(noStatuses.Diagnostics, d => d.Path == "requests[0].not_found");
        Assert.Contains(badFailure.Diagnostics, d => d.Path == "fail_when.when");
        Assert.Contains(badFailure.Diagnostics, d => d.Path == "fail_when.message");
        Assert.Contains(badFailure.Diagnostics, d => d.Path == "fail_when.error");
    }

    [Fact]
    public void FR619_a_data_source_example_runs_fail_when_on_its_responses()
    {
        var (json, problem) = Runtime.Packs.PackYaml.Read(SnapshotYaml);
        Assert.Null(problem);
        var definition = RuleDefinitionForm.Normalise(UserPackRuleType.Fetch, json!.Value.GetRawText());
        const string Closed = """
            [{ "name": "closed", "inputs": { "q": { "slug": "rain" } }, "responses": { "market": { "id": "m1", "closed": true }, "book": { "bid": 1 } }, "findings": ["rain has closed"] }]
            """;
        const string Open = """
            [{ "name": "open", "inputs": { "q": { "slug": "rain" } }, "responses": { "market": { "id": "m1", "closed": false }, "book": { "bid": 1 } }, "findings": ["rain has closed"] }]
            """;

        Assert.Empty(RuleValidation.Validate("snapshot", UserPackRuleType.Fetch, definition, Closed, Ct).Diagnostics);
        Assert.Equal(RuleErrorCodes.ExampleFailed, Assert.Single(RuleValidation.Validate("snapshot", UserPackRuleType.Fetch, definition, Open, Ct).Diagnostics).Code);
    }
}
