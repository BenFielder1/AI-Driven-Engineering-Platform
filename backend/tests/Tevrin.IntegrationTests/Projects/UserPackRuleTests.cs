using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Auth;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Packs;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-513, FR-514, FR-520 (1.0.0 M94): <c>…/pack/rules</c>, the rule tester <c>…/pack/rules/{key}/test</c> and
/// <c>GET /api/rules/catalogue</c>. Rules have the other components' CRUD, permissions, conflicts, limits and usage; a
/// definition problem is refused with its code and position; a failing example is saved but keeps the pack from running
/// (409 <c>PACK_INVALID</c>) and publishing (<c>canPublish</c> false); rules export, import and are frozen in the draft
/// version a run pins.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class UserPackRuleTests(TevrinApiFactory factory)
{
    private const string Route = "/api/engine-projects/{id:guid}/pack";

    private static readonly string[] NotesOnly = ["notes"];

    private static readonly string[] Macros = ["all", "exists", "map", "filter"];

    private static readonly int[] NotAnObject = [1];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PackPath(ProjectFixture fixture) => UserPackApi.PackPath(fixture);

    /// <summary>The notes pipeline with its draft stage validated by the rule <c>has-note</c>.</summary>
    private static string YamlWithRule() =>
        UserPackApi.Yaml.Replace("    output: note\n", "    output: note\n    validate:\n      - { rule: has-note }\n", StringComparison.Ordinal);

    private static object Definition(string that = "note != null", string message = "the note is missing") => new
    {
        inputs = new { note = "output" },
        checks = new[] { new { id = "N1", kind = "require", that, message } },
    };

    private static readonly object[] WrittenExample = [new { name = "written", inputs = new { note = "Hi" }, findings = Array.Empty<string>() }];

    private static Task<HttpResponseMessage> CreateRuleAsync(ProjectFixture fixture, object? definition = null, object[]? examples = null, string key = "has-note", HttpClient? client = null) =>
        (client ?? fixture.Contributor.Client).PostAsJsonAsync(
            $"{PackPath(fixture)}/rules",
            new { key, type = "check", title = "Has a note", definition = definition ?? Definition(), examples = examples ?? WrittenExample },
            Ct);

    private static Task<HttpResponseMessage> PutRuleAsync(ProjectFixture fixture, uint version, object? definition = null, object[]? examples = null) =>
        fixture.Contributor.Client.PutAsJsonAsync(
            $"{PackPath(fixture)}/rules/has-note",
            new { type = "check", title = "Has a note", definition = definition ?? Definition(), examples = examples ?? WrittenExample, version },
            Ct);

    private static Task<HttpResponseMessage> TestAsync(ProjectFixture fixture, object body, HttpClient? client = null, string key = "has-note") =>
        (client ?? fixture.Contributor.Client).PostAsJsonAsync($"{PackPath(fixture)}/rules/{key}/test", body, Ct);

    /// <summary>A blank pack with the writer agent, the note template, the rule and the notes pipeline naming it.</summary>
    private async Task<ProjectFixture> RuleFixtureAsync()
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateRuleAsync(fixture), HttpStatusCode.Created);
        await UserPackApi.BuildAsync(fixture, yaml: YamlWithRule());
        return fixture;
    }

    [Fact]
    public async Task FR513_a_Contributor_creates_a_rule_a_Viewer_reads_it_with_its_users_an_outsider_gets_404_and_anonymous_401()
    {
        using var fixture = await RuleFixtureAsync();

        var rules = await ProjectApi.ReadAsync<List<PackRuleDto>>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/rules", Ct));
        var rule = Assert.Single(rules);
        Assert.Equal(("has-note", UserPackRuleType.Check, "Has a note"), (rule.Key, rule.Type, rule.Title));
        Assert.Equal(NotesOnly, rule.UsedBy);
        Assert.Empty(rule.Diagnostics);
        Assert.Equal("note != null", rule.Definition.GetProperty("checks")[0].GetProperty("that").GetString());
        Assert.Equal("written", rule.Examples[0].GetProperty("name").GetString());
        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));
        Assert.Equal(1, pack.Counts.Rules);
        Assert.True(pack.Readiness.CanRun);
        Assert.Equal([new RuleReadinessDto("has-note", "Has a note", 0)], pack.Readiness.Rules);

        await Problems.AssertAsync(await CreateRuleAsync(fixture, key: "other", client: fixture.Viewer.Client), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync($"{PackPath(fixture)}/rules", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/rules/ghost", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{PackPath(fixture)}/rules", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR513_a_stale_version_or_a_used_key_is_CONFLICT_a_bad_key_VALIDATION_and_a_used_rule_cant_be_deleted()
    {
        using var fixture = await RuleFixtureAsync();
        var rule = await ProjectApi.ReadAsync<PackRuleDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/rules/has-note", Ct));
        await ProjectApi.ReadAsync<PackRuleDto>(await PutRuleAsync(fixture, rule.Version, Definition(message: "no note")));

        await Problems.AssertAsync(await PutRuleAsync(fixture, rule.Version), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync(await CreateRuleAsync(fixture), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync(await CreateRuleAsync(fixture, key: "Bad Key"), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        var inUse = await Problems.AssertAsync(await fixture.Contributor.Client.DeleteAsync($"{PackPath(fixture)}/rules/has-note", Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Equal(NotesOnly, inUse.GetProperty("details").EnumerateArray().Select(d => d.GetString()));

        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Contributor.Client.DeleteAsync($"{PackPath(fixture)}/pipelines/notes", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Contributor.Client.DeleteAsync($"{PackPath(fixture)}/rules/has-note", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR511_FR513_a_definition_problem_is_VALIDATION_under_its_field_with_its_code_and_position_and_nothing_is_saved()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);

        var problem = await Problems.AssertAsync(
            await CreateRuleAsync(fixture, Definition(that: "eval(note)")), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        var messages = problem.GetProperty("errors").GetProperty("definition.checks[0].that").EnumerateArray().Select(m => m.GetString()).ToList();
        Assert.StartsWith("FORMULA_UNKNOWN_NAME (at 0): ", Assert.Single(messages), StringComparison.Ordinal);
        Assert.Empty(await ProjectApi.ReadAsync<List<PackRuleDto>>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/rules", Ct)));
    }

    [Fact]
    public async Task FR513_4_103_a_rule_over_20_checks_or_a_pack_over_60_rules_is_LIMIT_EXCEEDED_naming_the_limit()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var check = new { kind = "require", that = "true", message = "x" };
        var tooMany = new { checks = Enumerable.Repeat(check, PackLimits.MaxRuleChecks + 1).ToArray() };

        var checks = await Problems.AssertAsync(await CreateRuleAsync(fixture, tooMany, []), HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal(PackLimits.Names.RuleChecks, checks.GetProperty("reason").GetString());
        object[] largeExamples = [new { name = "large", inputs = new { note = new string('a', PackLimits.MaxRuleExamplesBytes) }, findings = Array.Empty<string>() }];
        var examples = await Problems.AssertAsync(await CreateRuleAsync(fixture, examples: largeExamples), HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal(PackLimits.Names.RuleExamples, examples.GetProperty("reason").GetString());

        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.PackRules.AddRange(Enumerable.Range(0, PackLimits.MaxRules).Select(i => new PackRule
            {
                PackId = pack.Id,
                Key = $"rule-{i:00}",
                Type = UserPackRuleType.Check,
                Title = "Rule",
                Definition = """{"checks":[{"kind":"require","that":"true","message":"x"}]}""",
            }));
            await db.SaveChangesAsync(Ct);
        });
        var rules = await Problems.AssertAsync(await CreateRuleAsync(fixture), HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal(PackLimits.Names.Rules, rules.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task FR514_a_rule_edited_so_an_example_now_finds_something_reports_RULE_EXAMPLE_FAILED_and_the_pack_cant_run_or_publish()
    {
        using var fixture = await RuleFixtureAsync();
        var rule = await ProjectApi.ReadAsync<PackRuleDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/rules/has-note", Ct));

        var edited = await ProjectApi.ReadAsync<PackRuleDto>(await PutRuleAsync(fixture, rule.Version, Definition(that: "note == null")));

        var diagnostic = Assert.Single(edited.Diagnostics);
        Assert.Equal(("RULE_EXAMPLE_FAILED", "examples.written"), (diagnostic.Code, diagnostic.Path));
        Assert.Contains("'has-note'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("'written'", diagnostic.Message, StringComparison.Ordinal);
        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));
        Assert.False(pack.Readiness.CanRun);
        Assert.False(pack.Readiness.CanPublish);
        Assert.Equal([new RuleReadinessDto("has-note", "Has a note", 1)], pack.Readiness.Rules);
        var refused = await Problems.AssertAsync(await UserPackApi.StartAsync(fixture), HttpStatusCode.Conflict, ErrorCodes.PackInvalid);
        Assert.Equal("Rule 'has-note': examples fail. Fix the rule or its examples first.", refused.GetProperty("title").GetString());
        Assert.Contains(
            refused.GetProperty("details").EnumerateArray().Select(d => d.GetString()!),
            d => d.StartsWith("RULE_EXAMPLE_FAILED at rules.has-note:examples.written", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR463_FR513_a_draft_run_freezes_the_rule_in_its_pinned_version_and_an_edit_makes_a_new_version()
    {
        using var fixture = await RuleFixtureAsync();
        var first = await ProjectApi.ReadAsync<PipelineRunDto>(await UserPackApi.StartAsync(fixture), HttpStatusCode.Created);
        var rule = await ProjectApi.ReadAsync<PackRuleDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/rules/has-note", Ct));

        await ProjectApi.ReadAsync<PackRuleDto>(await PutRuleAsync(fixture, rule.Version, Definition(message: "write the note")));
        await ProjectApi.ReadAsync<PipelineRunDto>(await UserPackApi.StartAsync(fixture), HttpStatusCode.Created);

        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));
        var versions = await ProjectApi.WithDbAsync(factory, db => db.PackVersions.AsNoTracking().Where(v => v.PackId == pack.Id).ToListAsync(Ct));
        Assert.Equal(2, versions.Count);
        var pinned = versions.Single(v => v.Id == first.PackVersionId);
        using var snapshot = JsonDocument.Parse(pinned.Snapshot);
        var frozen = Assert.Single(snapshot.RootElement.GetProperty("rules").EnumerateArray());
        Assert.Equal("has-note", frozen.GetProperty("key").GetString());
        Assert.Equal("the note is missing", frozen.GetProperty("definition").GetProperty("checks")[0].GetProperty("message").GetString());
        Assert.False(frozen.TryGetProperty("examples", out _));
    }

    [Fact]
    public async Task FR462_FR513_an_exported_rule_imports_into_a_blank_project_with_its_examples()
    {
        using var source = await RuleFixtureAsync();
        var zip = await (await source.Viewer.Client.GetAsync($"{PackPath(source)}/export", Ct)).Content.ReadAsByteArrayAsync(Ct);
        using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
        {
            Assert.Contains(archive.Entries, e => e.FullName == "rules/has-note.rule.yaml");
        }

        using var target = await UserPackApi.BlankFixtureAsync(factory);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(zip);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "files", "pack.tevrin-pack.zip");
        var imported = await ProjectApi.ReadAsync<PackImportResultDto>(await target.Contributor.Client.PostAsync($"{PackPath(target)}/import", form, Ct));

        Assert.Contains(imported.Added, c => c.Kind == "rule" && c.Key == "has-note");
        Assert.Equal(1, imported.Pack.Counts.Rules);
        var rule = await ProjectApi.ReadAsync<PackRuleDto>(await target.Viewer.Client.GetAsync($"{PackPath(target)}/rules/has-note", Ct));
        Assert.Equal(("written", NotesOnly[0]), (rule.Examples[0].GetProperty("name").GetString(), rule.UsedBy[0]));
        Assert.Empty(rule.Diagnostics);
    }

    [Fact]
    public async Task FR462_FR513_an_uploaded_rule_file_with_an_unknown_function_is_IMPORT_INVALID_at_its_path()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        const string Text = "type: check\ninputs: { note: output }\nchecks:\n  - { kind: require, that: \"eval(note)\", message: \"x\" }\n";
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(Text));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "files", "has-note.rule.yaml");

        var problem = await Problems.AssertAsync(await fixture.Contributor.Client.PostAsync($"{PackPath(fixture)}/import", form, Ct), HttpStatusCode.BadRequest, ErrorCodes.ImportInvalid);

        var only = Assert.Single(problem.GetProperty("problems").EnumerateArray());
        Assert.Equal("has-note.rule.yaml", only.GetProperty("path").GetString());
        Assert.Contains("FORMULA_UNKNOWN_NAME", only.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR514_the_tester_runs_the_saved_rule_on_inputs_or_an_example_with_a_trace()
    {
        using var fixture = await RuleFixtureAsync();

        var missing = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await TestAsync(fixture, new { inputs = new { note = (string?)null } }));
        var written = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await TestAsync(fixture, new { example = "written" }));

        Assert.Equal(["N1: the note is missing"], missing.Findings);
        Assert.False(missing.Passed);
        Assert.Null(missing.Output);
        Assert.Contains(missing.Trace, t => t.Path == "checks[0].that" && t.Formula == "note != null" && t.Value is { ValueKind: JsonValueKind.False });
        Assert.Equal((false, (string?)null), (missing.LimitHit, missing.Error?.Code));
        Assert.Empty(written.Findings);
        Assert.Equal((true, 0), (written.Passed, written.Expected!.Count));
    }

    [Fact]
    public async Task FR514_the_tester_reports_an_unsaved_definitions_problems_with_their_position_and_runs_an_unsaved_rule()
    {
        using var fixture = await RuleFixtureAsync();

        var broken = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await TestAsync(fixture, new { definition = Definition(that: "note !=") }));
        var unsaved = await ProjectApi.ReadAsync<PackRuleTestResultDto>(
            await TestAsync(fixture, new { type = "check", definition = Definition(that: "note == \"Hi\""), inputs = new { note = "Bye" } }, key: "draft-rule"));

        var diagnostic = Assert.Single(broken.Diagnostics);
        Assert.Equal(("FORMULA_SYNTAX", "checks[0].that"), (diagnostic.Code, diagnostic.Path));
        Assert.NotNull(diagnostic.Position);
        Assert.Empty(broken.Trace);
        Assert.Equal(["N1: the note is missing"], unsaved.Findings);
    }

    [Fact]
    public async Task FR514_the_tester_refuses_bad_inputs_an_unknown_example_an_unknown_rule_and_a_Viewer()
    {
        using var fixture = await RuleFixtureAsync();

        await Problems.AssertAsync(await TestAsync(fixture, new { inputs = NotAnObject }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await TestAsync(fixture, new { example = "ghost" }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await TestAsync(fixture, new { inputs = new { } }, key: "ghost"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await TestAsync(fixture, new { inputs = new { } }, key: "Bad_Key"), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await TestAsync(fixture, new { inputs = new { } }, fixture.Viewer.Client), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
    }

    [Fact]
    public void FR514_rule_writes_and_tests_cap_the_body_and_tests_are_rate_limited_per_user()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith(Route + "/rules", StringComparison.Ordinal) == true)
            .ToList();
        static string? Method(RouteEndpoint e) => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods is [var first, ..] ? first : null;
        var capped = endpoints.Where(e => Method(e) is "POST" or "PUT").ToList();
        var test = Assert.Single(endpoints, e => e.RoutePattern.RawText!.EndsWith("/test", StringComparison.Ordinal));

        Assert.Equal(3, capped.Count);
        Assert.All(capped, e => Assert.Equal(UserPackRuleEndpoints.MaxRuleRequestBytes, e.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize));
        Assert.Equal(AuthConstants.RuleTestRateLimit, test.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
    }

    [Fact]
    public async Task FR520_any_signed_in_user_reads_the_catalogue_and_anonymous_gets_401()
    {
        var user = await ApiSession.RegisterAsync(factory);

        var catalogue = await ProjectApi.ReadAsync<RuleCatalogueDto>(await user.Client.GetAsync("/api/rules/catalogue", Ct));

        Assert.Equal(Tevrin.Engine.Domain.Rules.CheckKinds.All.Count, catalogue.CheckKinds.Count);
        Assert.Contains(catalogue.Functions, f => f.Name == "round" && f.ExampleResult == "0.13" && f.Parameters.Count > 0);
        Assert.Equal(Macros, catalogue.Macros.Select(m => m.Name));
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/rules/catalogue", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR622_any_signed_in_user_lists_the_built_ins_and_anonymous_gets_401()
    {
        var user = await ApiSession.RegisterAsync(factory);

        using var response = await user.Client.GetAsync("/api/packs/built-ins", Ct);
        var raw = await response.Content.ReadAsStringAsync(Ct);
        var builtIns = await ProjectApi.ReadAsync<List<PackBuiltInDto>>(response);

        Assert.Equal(Tevrin.Packs.PackBuiltIns.All.Select(b => b.Name), builtIns.Select(b => b.Name));
        var resolve = Assert.Single(builtIns, b => b.Name == "forecasting.resolve");
        Assert.Equal(("forecasting", PackBuiltInKindDto.Handler, "Check the resolution"), (resolve.PackId, resolve.Kind, resolve.Title));
        Assert.Contains("market", resolve.Inputs);
        Assert.Equal(["Polymarket"], resolve.Providers);
        var grounding = Assert.Single(builtIns, b => b.Name == "markets.case-grounding");
        Assert.Equal((PackBuiltInKindDto.Guard, 0), (grounding.Kind, grounding.Providers.Count));
        Assert.Contains("\"kind\":\"guard\"", raw, StringComparison.Ordinal);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/packs/built-ins", Ct)).StatusCode);
    }
}
