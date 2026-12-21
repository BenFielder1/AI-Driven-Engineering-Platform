using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Packs;
using Tevrin.IntegrationTests.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Coach;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-441, FR-452–FR-459, FR-463, FR-464, FR-466 (1.0.0 M89): a blank engine project's user pack, edited through
/// <c>/api/engine-projects/{id}/pack</c>, and its draft runs, each pinned to the pack version it started from.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class UserPackTests(TevrinApiFactory factory)
{
    private const string Yaml = UserPackApi.Yaml;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PackPath(ProjectFixture fixture) => UserPackApi.PackPath(fixture);

    private Task<ProjectFixture> BlankFixtureAsync() => UserPackApi.BlankFixtureAsync(factory);

    private static Task BuildAsync(ProjectFixture fixture, string prompt = "Write a short note.", string yaml = Yaml) =>
        UserPackApi.BuildAsync(fixture, prompt, yaml);

    private static Task<HttpResponseMessage> StartAsync(ProjectFixture fixture, string pipelineId = "notes") => UserPackApi.StartAsync(fixture, pipelineId);

    private static Task<HttpResponseMessage> PutAgentAsync(ProjectFixture fixture, string title, string prompt, uint version) =>
        fixture.Contributor.Client.PutAsJsonAsync($"{PackPath(fixture)}/agents/writer", new { title, prompt, version }, Ct);

    [Fact]
    public async Task FR441_FR452_a_blank_source_creates_a_user_pack_titled_after_the_project()
    {
        using var fixture = await BlankFixtureAsync();

        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));

        Assert.Equal((PackKind.User, null), (fixture.Project.Pack!.Kind, fixture.Project.Pack.Slug));
        Assert.Equal((fixture.Project.Name, (string?)null), (pack.Title, pack.Slug));
        Assert.Equal(new UserPackCountsDto(0, 0, 0, 0, 0, 0, 0), pack.Counts);
        var record = await ProjectApi.WithDbAsync(factory, db => db.Packs.AsNoTracking().SingleAsync(p => p.Id == pack.Id, Ct));
        Assert.Equal((fixture.Project.Id, fixture.Owner.User!.Id), (record.ProjectId, record.CreatedBy));
    }

    [Fact]
    public async Task FR452_a_Viewer_reads_a_Contributor_writes_an_outsider_gets_404_and_anonymous_401()
    {
        using var fixture = await BlankFixtureAsync();
        await BuildAsync(fixture);

        var agents = await ProjectApi.ReadAsync<List<PackAgentDto>>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents", Ct));
        Assert.Equal(["writer"], agents.Select(a => a.Key));
        await Problems.AssertAsync(
            await fixture.Viewer.Client.PostAsJsonAsync($"{PackPath(fixture)}/agents", new { key = "editor", title = "Editor", prompt = "Edit." }, Ct),
            HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(
            await fixture.Viewer.Client.PatchAsJsonAsync(PackPath(fixture), new { title = "Mine", version = 0 }, Ct),
            HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync($"{PackPath(fixture)}/agents", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.GetAsync($"{PackPath(fixture)}/agents/ghost", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{PackPath(fixture)}/agents", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR453_a_changed_prompt_raises_prompt_version_3_to_4_and_a_title_only_save_keeps_3()
    {
        using var fixture = await BlankFixtureAsync();
        await BuildAsync(fixture);
        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents/writer", Ct));
        Assert.Equal(1, agent.PromptVersion);
        agent = await ProjectApi.ReadAsync<PackAgentDto>(await PutAgentAsync(fixture, "Writer", "Version two.", agent.Version));
        agent = await ProjectApi.ReadAsync<PackAgentDto>(await PutAgentAsync(fixture, "Writer", "Version three.", agent.Version));
        Assert.Equal(3, agent.PromptVersion);

        var titleOnly = await ProjectApi.ReadAsync<PackAgentDto>(await PutAgentAsync(fixture, "Note writer", "Version three.", agent.Version));
        var changed = await ProjectApi.ReadAsync<PackAgentDto>(await PutAgentAsync(fixture, "Note writer", "Version four.", titleOnly.Version));

        Assert.Equal(("Note writer", 3), (titleOnly.Title, titleOnly.PromptVersion));
        Assert.Equal(4, changed.PromptVersion);
    }

    [Fact]
    public async Task FR452_a_stale_version_or_a_used_key_is_CONFLICT_and_a_bad_key_VALIDATION()
    {
        using var fixture = await BlankFixtureAsync();
        await BuildAsync(fixture);
        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents/writer", Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(await PutAgentAsync(fixture, "Writer", "Newer.", agent.Version));

        await Problems.AssertAsync(await PutAgentAsync(fixture, "Writer", "Stale.", agent.Version), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"{PackPath(fixture)}/agents", new { key = "writer", title = "Again", prompt = "Hi." }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"{PackPath(fixture)}/agents", new { key = "Bad Key", title = "Bad", prompt = "Hi." }, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));
        await ProjectApi.ReadAsync<UserPackDto>(await fixture.Contributor.Client.PatchAsJsonAsync(PackPath(fixture), new { title = "Renamed", version = pack.Version }, Ct));
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PatchAsJsonAsync(PackPath(fixture), new { title = "Again", version = pack.Version }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.Conflict);
    }

    [Fact]
    public async Task FR452_4_103_a_component_a_pipeline_uses_cant_be_deleted_and_an_unused_one_can()
    {
        using var fixture = await BlankFixtureAsync();
        await BuildAsync(fixture);

        await Problems.AssertAsync(
            await fixture.Contributor.Client.DeleteAsync($"{PackPath(fixture)}/agents/writer", Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Contributor.Client.DeleteAsync($"{PackPath(fixture)}/pipelines/notes", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Contributor.Client.DeleteAsync($"{PackPath(fixture)}/agents/writer", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR453_FR454_FR458_agents_templates_and_flows_show_the_pipelines_and_flows_that_use_them()
    {
        using var fixture = await BlankFixtureAsync();
        await BuildAsync(fixture);
        var client = fixture.Contributor.Client;
        var flow = await ProjectApi.ReadAsync<PackFlowDto>(
            await client.PostAsJsonAsync(
                $"{PackPath(fixture)}/flows",
                new { key = "drafts", title = "Drafts", kind = "variants", config = new { agent = "writer", count = 2, select = "gate" } },
                Ct),
            HttpStatusCode.Created);
        Assert.Empty(flow.UsedBy);

        var agents = await ProjectApi.ReadAsync<List<PackAgentDto>>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents", Ct), HttpStatusCode.OK);
        Assert.Equal(["notes", "flow drafts"], Assert.Single(agents).UsedBy);
        var writer = await ProjectApi.ReadAsync<PackAgentDto>(await client.GetAsync($"{PackPath(fixture)}/agents/writer", Ct), HttpStatusCode.OK);
        Assert.Equal(["notes", "flow drafts"], writer.UsedBy);
        var templates = await ProjectApi.ReadAsync<List<PackArtifactTemplateDto>>(await client.GetAsync($"{PackPath(fixture)}/artifacts", Ct), HttpStatusCode.OK);
        Assert.Equal(["notes"], Assert.Single(templates).UsedBy);
        var flows = await ProjectApi.ReadAsync<List<PackFlowDto>>(await client.GetAsync($"{PackPath(fixture)}/flows", Ct), HttpStatusCode.OK);
        Assert.Empty(Assert.Single(flows).UsedBy);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{PackPath(fixture)}/pipelines/notes", Ct)).StatusCode);
        var updated = await ProjectApi.ReadAsync<PackAgentDto>(
            await client.PutAsJsonAsync($"{PackPath(fixture)}/agents/writer", new { title = "Writer", prompt = "Write.", version = writer.Version }, Ct),
            HttpStatusCode.OK);
        Assert.Equal(["flow drafts"], updated.UsedBy);
    }

    [Fact]
    public async Task FR452_a_full_pack_is_LIMIT_EXCEEDED()
    {
        using var fixture = await BlankFixtureAsync();
        var packId = fixture.Project.Pack!.Id;
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            for (var i = 0; i < PackLimits.MaxAgents; i++)
            {
                db.PackAgents.Add(new PackAgent { PackId = packId, Key = $"agent-{i:D2}", Title = "Agent", Prompt = "Hi." });
            }

            await db.SaveChangesAsync(Ct);
        });

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync($"{PackPath(fixture)}/agents", new { key = "one-more", title = "One more", prompt = "Hi." }, Ct),
            HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
    }

    [Fact]
    public async Task FR454_an_invalid_schema_is_VALIDATION_and_FR459_canvas_mode_without_a_document_is_VALIDATION()
    {
        using var fixture = await BlankFixtureAsync();
        var client = fixture.Contributor.Client;

        await Problems.AssertAsync(
            await client.PostAsJsonAsync(
                $"{PackPath(fixture)}/artifacts",
                new { key = "post", title = "Post", format = "json", schema = new { type = 12 }, approval = "required", cascade = "downstream", input = false, scope = "run" },
                Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await ProjectApi.ReadAsync<PackArtifactTemplateDto>(
            await client.PostAsJsonAsync(
                $"{PackPath(fixture)}/artifacts",
                new { key = "post", title = "Post", format = "json", schema = new { type = "object" }, approval = "required", cascade = "downstream", input = false, scope = "run" },
                Ct),
            HttpStatusCode.Created);
        await Problems.AssertAsync(
            await client.PostAsJsonAsync($"{PackPath(fixture)}/pipelines", new { key = "drawn", title = "Drawn", mode = "canvas" }, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR452_FR624_an_official_pack_project_reads_the_official_pack_and_an_SDLC_project_has_no_pack()
    {
        // FR-624 (1.1.0) amends FR-452: an official pack's project has the builder (reads show the official content).
        using var fixture = await ProjectApi.EngineFixtureAsync(factory, CoachPack.PackId);
        using var sdlc = await ProjectApi.FixtureAsync(factory);

        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Owner.Client.GetAsync($"/api/engine-projects/{fixture.Project.Id}/pack", Ct));
        Assert.Equal((PackSourceDto.Official, CoachPack.PackId), (pack.Source, pack.Origin));
        await Problems.AssertAsync(
            await sdlc.Owner.Client.GetAsync($"/api/engine-projects/{sdlc.Project.Id}/pack", Ct), HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
    }

    [Fact]
    public async Task FR463_FR464_editing_the_prompt_never_changes_a_started_run_and_the_runs_pin_different_versions()
    {
        using var fixture = await BlankFixtureAsync();
        await BuildAsync(fixture, prompt: "Write a short note. (A)");
        var writer = new Support.ScriptedResponder("writer", "Note A.", "Note B.");
        var app = AgentJobs.WithResponders(factory, writer);

        // Run 1 starts at snapshot A; the prompt then changes; run 2 starts at snapshot B. Both run afterwards.
        var first = await ProjectApi.ReadAsync<PipelineRunDto>(await StartAsync(fixture), HttpStatusCode.Created);
        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents/writer", Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(await PutAgentAsync(fixture, "Writer", "Write a short note. (B)", agent.Version));
        var second = await ProjectApi.ReadAsync<PipelineRunDto>(await StartAsync(fixture), HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);

        Assert.NotNull(first.PackVersionId);
        Assert.NotNull(second.PackVersionId);
        Assert.NotEqual(first.PackVersionId, second.PackVersionId);
        var runs = await AgentJobs.RunsAsync(app, fixture.Project.Id);
        Assert.Equal("1", Assert.Single(runs, r => r.PipelineRunId == first.Id).PromptVersion);
        Assert.Equal("2", Assert.Single(runs, r => r.PipelineRunId == second.Id).PromptVersion);
        var prompts = writer.Requests.Select(r => string.Join("\n", r.Messages.Select(m => m.Content))).ToList();
        Assert.Single(prompts, p => p.Contains("(A)", StringComparison.Ordinal));
        Assert.Single(prompts, p => p.Contains("(B)", StringComparison.Ordinal));
        var versions = await ProjectApi.WithDbAsync(factory, db => db.PackVersions.AsNoTracking()
            .Where(v => v.PackId == fixture.Project.Pack!.Id).ToListAsync(Ct));
        Assert.Equal(2, versions.Count);
        Assert.All(versions, v => Assert.Equal((PackVersionState.Draft, (string?)null), (v.State, v.Version)));
    }

    [Fact]
    public async Task FR463_two_runs_of_the_same_content_share_one_draft_version()
    {
        using var fixture = await BlankFixtureAsync();
        await BuildAsync(fixture);

        var first = await ProjectApi.ReadAsync<PipelineRunDto>(await StartAsync(fixture), HttpStatusCode.Created);
        var second = await ProjectApi.ReadAsync<PipelineRunDto>(await StartAsync(fixture), HttpStatusCode.Created);

        Assert.Equal(first.PackVersionId, second.PackVersionId);
    }

    [Fact]
    public async Task FR466_a_pipeline_naming_an_official_guard_is_PACK_INVALID_with_DEF_USER_PACK_CODE()
    {
        using var fixture = await BlankFixtureAsync();
        var yaml = Yaml.Replace(
            "    output: note\n",
            "    output: note\n    validate:\n      - { guard: careers.cv-traceability }\n",
            StringComparison.Ordinal);
        await BuildAsync(fixture, yaml: yaml);

        var problem = await Problems.AssertAsync(await StartAsync(fixture), HttpStatusCode.Conflict, ErrorCodes.PackInvalid);

        Assert.Contains(
            problem.GetProperty("details").EnumerateArray(),
            d => d.GetString()!.StartsWith("DEF_USER_PACK_CODE at notes:", StringComparison.Ordinal));
        Assert.Equal(0, await ProjectApi.WithDbAsync(factory, db => db.PackVersions.CountAsync(v => v.PackId == fixture.Project.Pack!.Id, Ct)));
    }

    [Fact]
    public async Task FR464_a_user_pack_project_cant_run_an_official_pipeline_nor_an_official_project_a_user_pipeline()
    {
        using var blank = await BlankFixtureAsync();
        await BuildAsync(blank);
        using var coach = await ProjectApi.EngineFixtureAsync(factory, CoachPack.PackId);

        await Problems.AssertAsync(await StartAsync(blank, CoachPack.PipelineId), HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        await Problems.AssertAsync(await StartAsync(coach, "notes"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await StartAsync(blank, "ghost"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }
}
