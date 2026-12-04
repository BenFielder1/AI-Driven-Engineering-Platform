using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Auth;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Packs;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-459, FR-460, FR-466, FR-467 (1.0.0 M92): canvas pipelines saved through the pack API, their diagnostics
/// (<c>…/pipelines/{key}/validate</c>), draft runs of them, and the pack's readiness.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class UserPackCanvasTests(TevrinApiFactory factory)
{
    /// <summary>One agent node (writer → note) then the completed end.</summary>
    private const string Canvas = """
        {
          "nodes": [
            { "id": "draft", "type": "agent", "position": { "x": 0, "y": 0 }, "data": { "agent": "writer", "output": "note" } },
            { "id": "done", "type": "end", "position": { "x": 240, "y": 0 }, "data": { "status": "completed" } }
          ],
          "edges": [{ "id": "e1", "source": "draft", "target": "done", "kind": "success" }]
        }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static string PackPath(ProjectFixture fixture) => UserPackApi.PackPath(fixture);

    private static string ValidatePath(ProjectFixture fixture, string key = "drawn") => $"{PackPath(fixture)}/pipelines/{key}/validate";

    private async Task<ProjectFixture> CanvasFixtureAsync()
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{PackPath(fixture)}/pipelines", new { key = "drawn", title = "Drawn", mode = "canvas", canvas = Json(Canvas) }, Ct),
            HttpStatusCode.Created);
        return fixture;
    }

    [Fact]
    public async Task FR459_a_canvas_pipeline_is_saved_with_its_document_and_read_back()
    {
        using var fixture = await CanvasFixtureAsync();

        var pipeline = await ProjectApi.ReadAsync<UserPackPipelineDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/pipelines/drawn", Ct));

        Assert.Equal((UserPackPipelineMode.Canvas, (string?)null), (pipeline.Mode, pipeline.Yaml));
        Assert.Equal(2, pipeline.Canvas!.Value.GetProperty("nodes").GetArrayLength());
    }

    [Fact]
    public async Task FR459_an_invalid_document_is_saved_but_a_non_object_or_oversized_one_is_refused()
    {
        using var fixture = await CanvasFixtureAsync();
        var client = fixture.Contributor.Client;

        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await client.PostAsJsonAsync($"{PackPath(fixture)}/pipelines", new { key = "rough", title = "Rough", mode = "canvas", canvas = Json("""{ "nodes": [] }""") }, Ct),
            HttpStatusCode.Created);
        await Problems.AssertAsync(
            await client.PostAsJsonAsync($"{PackPath(fixture)}/pipelines", new { key = "listy", title = "Listy", mode = "canvas", canvas = Json("[]") }, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        var huge = $$"""{ "nodes": [], "pad": "{{new string('x', 500 * 1024)}}" }""";
        await Problems.AssertAsync(
            await client.PostAsJsonAsync($"{PackPath(fixture)}/pipelines", new { key = "huge", title = "Huge", mode = "canvas", canvas = Json(huge) }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
    }

    [Fact]
    public async Task FR460_validate_lists_no_diagnostics_for_the_saved_pipeline_and_names_the_node_of_an_unsaved_edit()
    {
        using var fixture = await CanvasFixtureAsync();
        var noEdge = Canvas.Replace("""[{ "id": "e1", "source": "draft", "target": "done", "kind": "success" }]""", "[]", StringComparison.Ordinal);

        var saved = await ProjectApi.ReadAsync<List<PipelineDiagnosticDto>>(await fixture.Viewer.Client.PostAsJsonAsync(ValidatePath(fixture), new { }, Ct));
        var unsaved = await ProjectApi.ReadAsync<List<PipelineDiagnosticDto>>(
            await fixture.Viewer.Client.PostAsJsonAsync(ValidatePath(fixture), new { canvas = Json(noEdge) }, Ct));

        Assert.Empty(saved);
        var diagnostic = Assert.Single(unsaved);
        Assert.Equal(("CANVAS_DEAD_END", "draft"), (diagnostic.Code, diagnostic.NodeId));
    }

    [Fact]
    public async Task FR460_validate_is_404_for_an_unknown_pipeline_and_an_outsider_and_401_anonymous()
    {
        using var fixture = await CanvasFixtureAsync();

        await Problems.AssertAsync(await fixture.Viewer.Client.PostAsJsonAsync(ValidatePath(fixture, "ghost"), new { }, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await fixture.Outsider.Client.PostAsJsonAsync(ValidatePath(fixture), new { }, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(ValidatePath(fixture), new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task FR466_a_canvas_pipeline_is_listed_and_starts_a_draft_run()
    {
        using var fixture = await CanvasFixtureAsync();

        var listed = await ProjectApi.ReadAsync<List<PipelineSummaryDto>>(await fixture.Viewer.Client.GetAsync($"/api/pipelines?projectId={fixture.Project.Id}", Ct));
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{fixture.Path}/pipeline-runs", new { pipelineId = "drawn", approvalMode = "strict" }, Ct),
            HttpStatusCode.Created);

        Assert.Contains(listed, p => p.Id == "drawn");
        Assert.NotNull(run.PackVersionId);
    }

    [Fact]
    public async Task FR467_the_pack_reports_readiness_per_pipeline_unused_components_and_missing_secrets()
    {
        using var fixture = await CanvasFixtureAsync();
        await ProjectApi.ReadAsync<PackAgentDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{PackPath(fixture)}/agents", new { key = "critic", title = "Critic", prompt = "Critique." }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{PackPath(fixture)}/pipelines", new { key = "rough", title = "Rough", mode = "canvas", canvas = Json("""{ "nodes": [{ "id": "solo", "type": "agent", "data": { "agent": "ghost" } }] }""") }, Ct),
            HttpStatusCode.Created);

        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));

        Assert.Equal([("drawn", 0), ("notes", 0), ("rough", 2)], pack.Readiness.Pipelines.Select(p => (p.Key, p.Errors)));
        Assert.Equal([new PackComponentRefDto("agent", "critic")], pack.Readiness.UnusedComponents);
        Assert.Empty(pack.Readiness.MissingSecrets);
        Assert.True(pack.Readiness.CanRun);
        Assert.False(pack.Readiness.CanPublish);
    }

    [Fact]
    public async Task FR466_a_valid_pipeline_runs_while_another_has_errors_and_the_invalid_one_is_PACK_INVALID()
    {
        using var fixture = await CanvasFixtureAsync();
        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{PackPath(fixture)}/pipelines", new { key = "rough", title = "Rough", mode = "canvas", canvas = Json("""{ "nodes": [{ "id": "solo", "type": "agent", "data": { "agent": "ghost" } }] }""") }, Ct),
            HttpStatusCode.Created);

        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{fixture.Path}/pipeline-runs", new { pipelineId = "drawn", approvalMode = "strict" }, Ct),
            HttpStatusCode.Created);
        var problem = await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"{fixture.Path}/pipeline-runs", new { pipelineId = "rough", approvalMode = "strict" }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.PackInvalid);
        var listed = await ProjectApi.ReadAsync<List<PipelineSummaryDto>>(await fixture.Viewer.Client.GetAsync($"/api/pipelines?projectId={fixture.Project.Id}", Ct));

        Assert.NotNull(run.PackVersionId);
        Assert.All(problem.GetProperty("details").EnumerateArray(), d => Assert.Contains(" at rough:", d.GetString()!, StringComparison.Ordinal));
        Assert.Equal(["drawn", "notes"], listed.Select(p => p.Id).Order(StringComparer.Ordinal));
        Assert.All(listed, p => Assert.StartsWith("user.", p.PackId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR459_FR460_a_yaml_over_500_KB_is_LIMIT_EXCEEDED_on_save_and_a_DEF_USER_PACK_LIMIT_diagnostic_on_validate()
    {
        using var fixture = await CanvasFixtureAsync();
        var huge = "pipeline: big\n#" + new string('x', 500 * 1024);

        var saved = await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"{PackPath(fixture)}/pipelines", new { key = "big", title = "Big", mode = "yaml", yaml = huge }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        var validated = await ProjectApi.ReadAsync<List<PipelineDiagnosticDto>>(
            await fixture.Viewer.Client.PostAsJsonAsync(ValidatePath(fixture), new { yaml = huge }, Ct));

        Assert.Equal("yaml", saved.GetProperty("reason").GetString());
        Assert.Equal("DEF_USER_PACK_LIMIT", Assert.Single(validated).Code);
    }

    [Fact]
    public void FR459_FR460_pipeline_writes_and_validate_cap_the_body_and_validate_is_rate_limited_per_user()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith(UserPackApiRoute + "/pipelines", StringComparison.Ordinal) == true)
            .ToList();
        static string? Method(RouteEndpoint e) => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods is [var first, ..] ? first : null;
        var capped = endpoints.Where(e => Method(e) is "POST" or "PUT").ToList();
        var validate = Assert.Single(endpoints, e => e.RoutePattern.RawText!.EndsWith("/validate", StringComparison.Ordinal));

        Assert.Equal(3, capped.Count);
        Assert.All(capped, e => Assert.Equal(UserPackEndpoints.MaxPipelineRequestBytes, e.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize));
        Assert.Equal(AuthConstants.PipelineValidateRateLimit, validate.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Equal(120, new TevrinAuthOptions.RateLimitSettings().PipelineValidatePerMinute);
    }

    private const string UserPackApiRoute = "/api/engine-projects/{id:guid}/pack";
}
