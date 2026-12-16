using System.Net;
using System.Net.Http.Json;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.IntegrationTests.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Coach;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-449, FR-450, FR-453, FR-466 (1.0.0 M89): a user pack's pipelines as its project's members see them: the
/// project-scoped pipeline list, the definition and graph by hash (never another project's), project-scope artefacts
/// from the pack's templates, and an agent's model preference at run time.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class UserPackPipelineTests(TevrinApiFactory factory)
{
    private static readonly string[] RequiredName = ["name"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string DefinitionPath(string hash) => $"/api/pipelines/notes/definitions/{hash}";

    [Fact]
    public async Task FR466_the_pipeline_list_for_a_user_pack_project_is_its_own_pipelines_and_404_for_an_outsider()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        using var coach = await ProjectApi.EngineFixtureAsync(factory, CoachPack.PackId);

        var listed = await ProjectApi.ReadAsync<List<PipelineSummaryDto>>(await fixture.Viewer.Client.GetAsync($"/api/pipelines?projectId={fixture.Project.Id}", Ct));
        var official = await ProjectApi.ReadAsync<List<PipelineSummaryDto>>(await coach.Viewer.Client.GetAsync($"/api/pipelines?projectId={coach.Project.Id}", Ct));
        var all = await ProjectApi.ReadAsync<List<PipelineSummaryDto>>(await fixture.Viewer.Client.GetAsync("/api/pipelines", Ct));

        var notes = Assert.Single(listed);
        Assert.Equal(("notes", "Notes"), (notes.Id, notes.Title));
        Assert.StartsWith("user.", notes.PackId, StringComparison.Ordinal);
        Assert.Contains(official, p => p.Id == CoachPack.PipelineId);
        Assert.DoesNotContain(all, p => p.Id == "notes");
        await Problems.AssertAsync(
            await fixture.Outsider.Client.GetAsync($"/api/pipelines?projectId={fixture.Project.Id}", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR449_FR466_a_user_pack_definition_and_graph_are_shown_only_through_a_project_the_caller_can_view()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        using var other = await UserPackApi.BlankFixtureAsync(factory);
        var hash = Assert.Single(await ProjectApi.ReadAsync<List<PipelineSummaryDto>>(
            await fixture.Viewer.Client.GetAsync($"/api/pipelines?projectId={fixture.Project.Id}", Ct))).Hash;

        // Before any run: the draft, through its project only.
        var draft = await ProjectApi.ReadAsync<PipelineDefinitionDto>(
            await fixture.Viewer.Client.GetAsync($"{DefinitionPath(hash)}?projectId={fixture.Project.Id}", Ct));
        Assert.Equal(("notes", hash), (draft.PipelineId, draft.Hash));
        await Problems.AssertAsync(await fixture.Viewer.Client.GetAsync(DefinitionPath(hash), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        // FR-450: a run's page loads its pinned definition and graph by hash.
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await UserPackApi.StartAsync(fixture), HttpStatusCode.Created);
        Assert.Equal(hash, run.DefinitionHash);
        var pinned = await ProjectApi.ReadAsync<PipelineDefinitionDto>(await fixture.Viewer.Client.GetAsync(DefinitionPath(hash), Ct));
        var graph = await ProjectApi.ReadAsync<DefinitionGraphDto>(await fixture.Viewer.Client.GetAsync($"{DefinitionPath(hash)}/graph", Ct));
        Assert.StartsWith("user.", pinned.PackId, StringComparison.Ordinal);
        Assert.NotEmpty(graph.Nodes);

        // Never another project's user pipeline.
        foreach (var path in new[] { DefinitionPath(hash), $"{DefinitionPath(hash)}/graph", $"{DefinitionPath(hash)}?projectId={fixture.Project.Id}" })
        {
            await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync(path, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
            await Problems.AssertAsync(await other.Owner.Client.GetAsync(path, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }

        await Problems.AssertAsync(
            await other.Owner.Client.GetAsync($"{DefinitionPath(hash)}?projectId={other.Project.Id}", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR466_project_scope_artifacts_use_the_user_packs_template_and_schema()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var yaml = UserPackApi.Yaml.Replace(
            "  note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }\n",
            "  note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }\n  profile: { title: Profile, format: json, schema: profile.schema.json, approval: required, cascade: none, scope: project }\n",
            StringComparison.Ordinal);
        await ProjectApi.ReadAsync<PackArtifactTemplateDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{UserPackApi.PackPath(fixture)}/artifacts",
                new
                {
                    key = "profile",
                    title = "Profile",
                    format = "json",
                    schema = new { type = "object", required = RequiredName },
                    approval = "required",
                    cascade = "none",
                    input = false,
                    scope = "project",
                },
                Ct),
            HttpStatusCode.Created);
        await UserPackApi.BuildAsync(fixture, yaml: yaml);
        var path = $"{fixture.Path}/pipelines/notes/artifacts/profile";

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"{path}/versions", new { content = new { age = 3 } }, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.InputInvalid);
        var created = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{path}/versions", new { content = new { name = "Ada" } }, Ct), HttpStatusCode.Created);
        var versions = await ProjectApi.ReadAsync<List<PipelineArtifactVersionDto>>(await fixture.Viewer.Client.GetAsync(path, Ct));

        Assert.Equal(("profile", "Profile", 1), (created.Key, created.Title, created.Version));
        Assert.Single(versions);
        await Problems.AssertAsync(await fixture.Viewer.Client.GetAsync($"{fixture.Path}/pipelines/notes/artifacts/note", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR453_an_agents_model_preference_is_used_at_run_time()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync($"{UserPackApi.PackPath(fixture)}/agents/writer", Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Contributor.Client.PutAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/agents/writer", new { title = agent.Title, prompt = agent.Prompt, model = "gpt-x", version = agent.Version }, Ct));
        var app = AgentJobs.WithResponders(factory, new Support.ScriptedResponder("writer", "A note."));

        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await UserPackApi.StartAsync(fixture), HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        var agentRun = Assert.Single(await AgentJobs.RunsAsync(app, fixture.Project.Id), r => r.PipelineRunId == run.Id);
        Assert.Equal("gpt-x", agentRun.Model);
    }
    [Fact]
    public async Task FR466_prompt_stats_of_a_user_pipeline_are_404_for_anyone_who_cant_view_a_project_that_ran_it()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        await ProjectApi.ReadAsync<PipelineRunDto>(await UserPackApi.StartAsync(fixture), HttpStatusCode.Created);

        await ProjectApi.ReadAsync<List<PromptStatsDto>>(await fixture.Viewer.Client.GetAsync("/api/pipelines/notes/prompt-stats", Ct));
        await ProjectApi.ReadAsync<List<PromptStatsDto>>(await fixture.Viewer.Client.GetAsync($"/api/pipelines/notes/prompt-stats?projectId={fixture.Project.Id}", Ct));
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync("/api/pipelines/notes/prompt-stats", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await fixture.Outsider.Client.GetAsync($"/api/pipelines/notes/prompt-stats?projectId={fixture.Project.Id}", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Theory]
    [InlineData("""{"type":"object","maximum":1e3}""", "schema")]
    [InlineData("""{"type":"object","type":"array"}""", "schema")]
    public async Task FR464_JSON_that_jsonb_would_change_is_VALIDATION(string schema, string field)
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var body = $$"""{"key":"post","title":"Post","format":"json","schema":{{schema}},"approval":"required","cascade":"none","input":false,"scope":"run"}""";
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        var problem = await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsync($"{UserPackApi.PackPath(fixture)}/artifacts", content, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        Assert.True(problem.TryGetProperty("errors", out var errors) && errors.TryGetProperty(field, out _), problem.ToString());
    }

    [Fact]
    public async Task FR452_a_created_components_location_names_its_key()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);

        var response = await fixture.Contributor.Client.PostAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/agents", new { key = "writer", title = "Writer", prompt = "Write." }, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"{UserPackApi.PackPath(fixture)}/agents/writer", response.Headers.Location?.OriginalString);
    }
}
