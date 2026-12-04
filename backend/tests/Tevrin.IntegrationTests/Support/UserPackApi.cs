using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Tevrin.Api.Features.Packs;
using Tevrin.Api.Features.Projects;

namespace Tevrin.IntegrationTests.Support;

/// <summary>FR-441, FR-452 (1.0.0): blank engine projects and a one-stage user pack (agent writer, template note,
/// pipeline notes) built through the pack API.</summary>
public static class UserPackApi
{
    public const string Yaml = """
        pipeline: notes
        version: 1
        title: Notes
        triggers: [{ kind: manual }]
        approval_modes: [advisory]
        default_approval_mode: advisory
        concurrency: { runs: many }
        start: [draft]
        artifacts:
          note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }
        statuses:
          draft: { generic: active }
          done: { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: draft
            agent: { key: writer, prompt: writer }
            output: note
          - id: done
            title: Done
            status: done

        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string PackPath(ProjectFixture fixture) => $"/api/engine-projects/{fixture.Project.Id}/pack";

    /// <summary>A blank engine project (its user pack titled after it) with a Contributor, a Viewer and an outsider.</summary>
    public static async Task<ProjectFixture> BlankFixtureAsync(WebApplicationFactory<Program> factory)
    {
        var owner = await ApiSession.RegisterAsync(factory);
        var project = await ProjectApi.ReadAsync<ProjectDto>(
            await owner.Client.PostAsJsonAsync("/api/engine-projects", new { name = ProjectApi.UniqueName("notes"), source = new { type = "blank" } }, Ct),
            HttpStatusCode.Created);
        var contributor = await ApiSession.RegisterAsync(factory);
        var viewer = await ApiSession.RegisterAsync(factory);
        var outsider = await ApiSession.RegisterAsync(factory);
        await ProjectApi.AddMemberInDbAsync(factory, project.Id, contributor.User!.Id, Tevrin.Domain.Access.ProjectRole.Contributor);
        await ProjectApi.AddMemberInDbAsync(factory, project.Id, viewer.User!.Id, Tevrin.Domain.Access.ProjectRole.Viewer);
        return new ProjectFixture(project, owner, contributor, viewer, outsider);
    }

    /// <summary>The writer agent, the note template and the notes pipeline.</summary>
    public static async Task BuildAsync(ProjectFixture fixture, string prompt = "Write a short note.", string yaml = Yaml)
    {
        var client = fixture.Contributor.Client;
        await ProjectApi.ReadAsync<PackAgentDto>(
            await client.PostAsJsonAsync($"{PackPath(fixture)}/agents", new { key = "writer", title = "Writer", prompt }, Ct), HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackArtifactTemplateDto>(
            await client.PostAsJsonAsync(
                $"{PackPath(fixture)}/artifacts",
                new { key = "note", title = "Note", format = "markdown", approval = "auto_lock", cascade = "downstream", input = false, scope = "run" },
                Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await client.PostAsJsonAsync($"{PackPath(fixture)}/pipelines", new { key = "notes", title = "Notes", mode = "yaml", yaml }, Ct), HttpStatusCode.Created);
    }

    public static Task<HttpResponseMessage> StartAsync(ProjectFixture fixture, string pipelineId = "notes") =>
        fixture.Contributor.Client.PostAsJsonAsync($"{fixture.Path}/pipeline-runs", new { pipelineId, approvalMode = "advisory" }, Ct);
}
