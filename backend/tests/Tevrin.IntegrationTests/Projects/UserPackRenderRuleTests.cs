using System.Net;
using System.Net.Http.Json;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-618 (1.1.0 M129, §4.129): template rules through <c>…/pack/rules</c>. A <c>render</c> rule saves (the
/// <c>ck_pack_rules_type</c> constraint allows it); the tester returns its document as a JSON string, for a saved rule or an
/// unsaved definition (the Rules page's live preview); a template that can't be filled in is one <c>RENDER_FAILED</c>
/// finding; a broken template is 400 with <c>FORMULA_SYNTAX</c> at its position; a reader can't test.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class UserPackRenderRuleTests(TevrinApiFactory factory)
{
    private static readonly string[] Items = ["a", "b"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object Report(string template = "# {{ title }}\n{{#each items as i}}\n- {{ i }}\n{{/each}}\n") => new
    {
        inputs = new { title = new { artifact = "report_title" }, items = new { artifact = "report_items" } },
        format = "markdown",
        template,
    };

    private static Task<HttpResponseMessage> CreateAsync(ProjectFixture fixture, object definition) =>
        fixture.Contributor.Client.PostAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/rules",
            new { key = "report", type = "render", title = "Report", definition, examples = Array.Empty<object>() },
            Ct);

    private static Task<HttpResponseMessage> TestAsync(ProjectFixture fixture, object body) =>
        fixture.Contributor.Client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/rules/report/test", body, Ct);

    [Fact]
    public async Task FR618_a_render_rule_saves_and_the_tester_returns_its_document()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var rule = await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, Report()), HttpStatusCode.Created);
        Assert.Equal(Tevrin.Engine.Domain.Packs.UserPackRuleType.Render, rule.Type);

        var tested = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await TestAsync(fixture, new { inputs = new { title = "Week *1*", items = Items } }));

        Assert.True(tested.Passed, string.Join(" | ", tested.Findings));
        Assert.Equal("# Week \\*1\\*\n- a\n- b\n", tested.Output!.Value.GetString());
    }

    [Fact]
    public async Task FR618_the_tester_previews_an_unsaved_template()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, Report()), HttpStatusCode.Created);

        var tested = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await TestAsync(fixture, new
        {
            type = "render",
            definition = Report("Hi {{ title }}"),
            inputs = new { title = "Sam", items = Array.Empty<string>() },
        }));

        Assert.Equal("Hi Sam", tested.Output!.Value.GetString());
    }

    [Fact]
    public async Task FR618_a_template_that_cant_be_filled_in_is_one_RENDER_FAILED_finding()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await ProjectApi.ReadAsync<PackRuleDto>(await CreateAsync(fixture, Report()), HttpStatusCode.Created);

        var tested = await ProjectApi.ReadAsync<PackRuleTestResultDto>(await TestAsync(fixture, new { inputs = new { title = new { a = 1 }, items = Array.Empty<string>() } }));

        Assert.False(tested.Passed);
        Assert.StartsWith("report: RENDER_FAILED: ", Assert.Single(tested.Findings), StringComparison.Ordinal);
        Assert.Null(tested.Output);
    }

    [Fact]
    public async Task FR618_a_broken_template_is_400_with_FORMULA_SYNTAX()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);

        var response = await CreateAsync(fixture, Report("{{#if title}}"));

        var body = await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.Validation);
        Assert.Contains("FORMULA_SYNTAX", body.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR618_a_reader_cant_create_a_render_rule()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);

        var response = await fixture.Viewer.Client.PostAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/rules", new { key = "report", type = "render", title = "Report", definition = Report() }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
