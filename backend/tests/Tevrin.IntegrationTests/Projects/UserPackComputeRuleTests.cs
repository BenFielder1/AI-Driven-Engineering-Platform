using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-514, FR-515, FR-516, FR-517 (1.0.0 M95), D-1.0.0-56: computations and data sources through <c>…/pack/rules</c>. A
/// computation's <c>let</c> and <c>output.value</c> are stored as ordered lists, the tester returns its computed output, a
/// user data source may not set <c>error_codes</c> (<c>DEF_USER_PACK_FIELD</c>), and the tester runs a data source's saved
/// example on its responses without sending a request.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class UserPackComputeRuleTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Computation() => new
    {
        inputs = new { note = "output" },
        let = new Dictionary<string, string> { ["words"] = "size(split(note, \" \"))", ["double"] = "words * 2" },
        output = new { format = "compact", value = new Dictionary<string, object> { ["zeta"] = "double", ["alpha"] = "words" } },
    };

    private static Task<HttpResponseMessage> CreateAsync(ProjectFixture fixture, string key, string type, object definition, object[]? examples = null) =>
        fixture.Contributor.Client.PostAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/rules",
            new { key, type, title = key, definition, examples = examples ?? [] },
            Ct);

    [Fact]
    public async Task FR515_D_1_0_0_56_a_computation_is_stored_as_ordered_lists_and_the_tester_returns_its_output()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);

        var rule = await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, "word-count", "compute", Computation()), HttpStatusCode.Created);
        var lets = rule.Definition.GetProperty("let");
        Assert.Equal(JsonValueKind.Array, lets.ValueKind);
        Assert.Equal(["words", "double"], lets.EnumerateArray().Select(e => e.GetProperty("name").GetString()));

        var tested = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await fixture.Contributor.Client.PostAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/rules/word-count/test", new { inputs = new { note = "one two three" } }, Ct));
        Assert.True(tested.Passed);
        Assert.Equal("""{"zeta":6,"alpha":3}""", tested.Output!.Value.GetRawText());
        Assert.NotEmpty(tested.Trace);
    }

    [Fact]
    public async Task FR517_a_user_data_source_with_error_codes_is_400_with_DEF_USER_PACK_FIELD()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var definition = new
        {
            @base = "https://api.example.com",
            requests = new[] { new { name = "a", path = "/a" } },
            error_codes = new { not_found = "MY_CODE" },
        };

        var response = await CreateAsync(fixture, "source", "fetch", definition);

        // A definition problem is 400 VALIDATION at its field, with its code in the message.
        var body = await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.Validation);
        Assert.Contains("DEF_USER_PACK_FIELD", body.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR516_the_tester_runs_a_data_source_example_on_its_responses_without_a_request()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var definition = new
        {
            @base = "https://api.example.com",
            requests = new[] { new { name = "market", path = "/markets/latest" } },
            shape = new Dictionary<string, string> { ["id"] = "market.id" },
        };
        object[] examples = [new { name = "found", inputs = new { }, responses = new { market = new { id = "m1" } }, output = new { id = "m1" }, findings = Array.Empty<string>() }];
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, "source", "fetch", definition, examples), HttpStatusCode.Created);

        var tested = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await fixture.Contributor.Client.PostAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/rules/source/test", new { example = "found" }, Ct));

        Assert.True(tested.Passed, string.Join(" | ", tested.Findings));
        Assert.Equal("m1", tested.Output!.Value.GetProperty("id").GetString());
    }

    // ---- real data source tests (FR-457's safeguards), secret uses ----

    private const string SecretValue = "sk-live-7d1e4c2b9a8f";

    private static object Source(string host = "api.acme.test") => new
    {
        @base = $"https://{host}",
        requests = new[] { new { name = "order", path = "/orders/latest", headers = new Dictionary<string, string> { ["Authorization"] = "secret(\"TOKEN\")" } } },
    };

    private WebApplicationFactory<Program> WithTransport(ScriptedToolTransport server) =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IHttpToolTransport>(server)));

    private static Task<HttpResponseMessage> TestSourceAsync(ProjectFixture fixture) =>
        fixture.Contributor.Client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/rules/source/test", new { inputs = new { } }, Ct);

    private static Task<HttpResponseMessage> SetSecretAsync(ProjectFixture fixture) =>
        fixture.Owner.Client.PutAsJsonAsync($"{UserPackApi.PackPath(fixture)}/secrets/TOKEN", new { value = SecretValue, description = "Acme" }, Ct);

    [Fact]
    public async Task FR516_4_122_a_data_source_secret_is_listed_with_its_user_and_setting_it_confirms_the_host()
    {
        await using var app = WithTransport(new ScriptedToolTransport());
        using var fixture = await UserPackApi.BlankFixtureAsync(app);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, "source", "fetch", Source()), HttpStatusCode.Created);

        var unset = Assert.Single(await ProjectApi.ReadAsync<List<PackSecretDto>>(await fixture.Owner.Client.GetAsync($"{UserPackApi.PackPath(fixture)}/secrets", Ct)));
        var set = await ProjectApi.ReadAsync<PackSecretDto>(await SetSecretAsync(fixture));

        Assert.Equal(("TOKEN", false), (unset.Name, unset.HasValue));
        Assert.Equal(["source"], unset.UsedBy);
        Assert.Equal(["api.acme.test"], set.ConfirmedHosts);
        Assert.Empty(set.UnconfirmedHosts);
    }

    [Fact]
    public async Task FR516_FR457_a_real_data_source_test_sends_the_secret_redacts_it_from_the_result_and_is_audited()
    {
        var server = new ScriptedToolTransport { Body = $$"""{ "id": "o1", "echo": "{{SecretValue}}" }""" };
        await using var app = WithTransport(server);
        using var fixture = await UserPackApi.BlankFixtureAsync(app);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, "source", "fetch", Source()), HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackSecretDto>(await SetSecretAsync(fixture));

        var response = await TestSourceAsync(fixture);
        var raw = await response.Content.ReadAsStringAsync(Ct);
        var tested = await ProjectApi.ReadAsync<PackRuleTestResultDto>(response);

        Assert.True(tested.Passed, string.Join(" | ", tested.Findings));
        Assert.DoesNotContain(SecretValue, raw, StringComparison.Ordinal);
        Assert.Equal(SecretValue, Assert.Single(server.Sent).Headers["Authorization"]);
        var audit = await ProjectApi.WithDbAsync(app, db => db.Events.AsNoTracking()
            .Where(e => e.ProjectId == fixture.Project.Id && e.Type == EventTypes.PackRuleTested).Select(e => e.Payload).ToListAsync(Ct));
        using var payload = JsonDocument.Parse(Assert.Single(audit));
        Assert.Equal(("source", "api.acme.test", "completed"),
            (payload.RootElement.GetProperty("rule").GetString(), payload.RootElement.GetProperty("host").GetString(), payload.RootElement.GetProperty("outcome").GetString()));
        Assert.DoesNotContain(SecretValue, audit[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR516_a_real_test_to_a_private_address_is_400_TOOL_CALL_BLOCKED_and_an_unset_secret_409_SECRET_REQUIRED()
    {
        var server = new ScriptedToolTransport();
        await using var app = WithTransport(server);
        using var fixture = await UserPackApi.BlankFixtureAsync(app);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, "source", "fetch", Source()), HttpStatusCode.Created);

        await Problems.AssertAsync(await TestSourceAsync(fixture), HttpStatusCode.Conflict, ErrorCodes.SecretRequired);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Contributor.Client.DeleteAsync($"{UserPackApi.PackPath(fixture)}/rules/source", Ct)).StatusCode);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, "source", "fetch", Source("internal.acme.test")), HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackSecretDto>(await SetSecretAsync(fixture));

        await Problems.AssertAsync(await TestSourceAsync(fixture), HttpStatusCode.BadRequest, ErrorCodes.ToolCallBlocked);
        Assert.Empty(server.Sent);
    }

    [Fact]
    public async Task FR457_FR516_real_data_source_tests_share_the_tool_testers_rate()
    {
        var server = new ScriptedToolTransport { Body = """{ "id": "o1" }""" };
        await using var app = WithTransport(server);
        using var fixture = await UserPackApi.BlankFixtureAsync(app);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, "source", "fetch", Source()), HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackSecretDto>(await SetSecretAsync(fixture));

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await TestSourceAsync(fixture)).StatusCode);
        }

        await Problems.AssertAsync(await TestSourceAsync(fixture), HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        Assert.Equal(10, server.Sent.Count);
    }
}
