using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-526 (1.0.0, M106), D-1.0.0-81: a user pack's Markdown run input is a JSON string on <c>api</c>: given at start or
/// submitted while the run waits, version 1 of the artefact is the text exactly; any other JSON value is
/// <c>INPUT_INVALID</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class MarkdownInputTests(TevrinApiFactory factory)
{
    private static readonly string[] HeadingArray = ["# Incident notes"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> StartAsync(ProjectFixture fixture, Dictionary<string, object>? inputs = null) =>
        fixture.Contributor.Client.PostAsJsonAsync(
            $"{fixture.Path}/pipeline-runs", new { pipelineId = MarkdownInputPack.PipelineKey, approvalMode = "advisory", inputs }, Ct);

    private static async Task<PipelineArtifactVersionDto> VersionOneAsync(ProjectFixture fixture, Guid runId) =>
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Viewer.Client.GetAsync($"/api/pipeline-runs/{runId}/artifacts/{MarkdownInputPack.InputKey}/versions/1", Ct));

    [Fact]
    public async Task FR526_Markdown_given_at_start_is_201_and_version_1_is_the_text_exactly()
    {
        using var fixture = await MarkdownInputPack.FixtureAsync(factory);

        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await StartAsync(fixture, new() { [MarkdownInputPack.InputKey] = MarkdownInputPack.Notes }), HttpStatusCode.Created);

        var version = await VersionOneAsync(fixture, run.Id);
        Assert.Equal((MarkdownInputPack.InputKey, 1), (version.Key, version.Version));
        Assert.Equal(MarkdownInputPack.Notes, version.Content);
    }

    [Fact]
    public async Task FR526_a_run_started_without_its_Markdown_waits_and_continues_when_the_text_is_submitted()
    {
        using var fixture = await MarkdownInputPack.FixtureAsync(factory);
        await using var app = AgentJobs.WithResponders(factory, new Support.ScriptedResponder("writer", "A note."));
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await StartAsync(fixture), HttpStatusCode.Created);
        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        var waiting = await ProjectApi.ReadAsync<PipelineRunDto>(await fixture.Viewer.Client.GetAsync($"/api/pipeline-runs/{run.Id}", Ct));
        Assert.Equal(("draft", GenericRunStatus.WaitingOnInput), (waiting.CurrentStage, waiting.Status));

        var submitted = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"/api/pipeline-runs/{run.Id}/inputs/{MarkdownInputPack.InputKey}", MarkdownInputPack.Notes, Ct),
            HttpStatusCode.Created);
        Assert.Equal((1, MarkdownInputPack.Notes), (submitted.Version, submitted.Content));
        Assert.Equal(GenericRunStatus.Active, (await ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct))).Status);

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        Assert.Single(await AgentJobs.RunsAsync(app, fixture.Project.Id), r => r.PipelineRunId == run.Id);
        Assert.Equal(MarkdownInputPack.Notes, (await VersionOneAsync(fixture, run.Id)).Content);
    }

    [Fact]
    public async Task FR526_an_object_or_an_array_for_a_Markdown_input_is_INPUT_INVALID_at_start_and_on_submit()
    {
        using var fixture = await MarkdownInputPack.FixtureAsync(factory);
        foreach (var value in new object[] { new { a = 1 }, HeadingArray })
        {
            var refused = await Problems.AssertAsync(
                await StartAsync(fixture, new() { [MarkdownInputPack.InputKey] = value }), HttpStatusCode.BadRequest, ErrorCodes.InputInvalid);
            Assert.Contains(refused.GetProperty("details").EnumerateArray(), d => d.GetString() == MarkdownInputPack.NotAStringDetail);
        }

        Assert.Empty(await ProjectApi.WithDbAsync(factory, db => db.PipelineRuns.AsNoTracking().Where(r => r.ProjectId == fixture.Project.Id).ToListAsync(Ct)));

        var run = await ProjectApi.ReadAsync<PipelineRunDto>(await StartAsync(fixture), HttpStatusCode.Created);
        var input = $"/api/pipeline-runs/{run.Id}/inputs/{MarkdownInputPack.InputKey}";
        await Problems.AssertAsync(await fixture.Contributor.Client.PostAsJsonAsync(input, new { a = 1 }, Ct), HttpStatusCode.BadRequest, ErrorCodes.InputInvalid);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(input, HeadingArray, Ct), HttpStatusCode.BadRequest, ErrorCodes.InputInvalid);
        Assert.Empty(await ProjectApi.WithDbAsync(factory, db => db.Artifacts.AsNoTracking().Where(a => a.PipelineRunId == run.Id).ToListAsync(Ct)));
    }
}

/// <summary>FR-526: the notes user pack plus an <c>incident_notes</c> Markdown run input and an <c>incident</c> pipeline whose
/// draft stage requires it (FR-335), so a run started without it waits on input.</summary>
internal static class MarkdownInputPack
{
    public const string InputKey = "incident_notes";
    public const string PipelineKey = "incident";
    public const string NotAStringDetail = "/: The input must be a string of Markdown.";

    /// <summary>Markdown with headings, a list, a code block, blank lines, a non-ASCII character and a trailing newline.</summary>
    public const string Notes = "# Incident notes\n\n## What happened\n\n- The export button failed at 09:14 — \"500\" <again>.\n- Rolled back at 09:40.\n\n```\nGET /api/export 500\n```\n\n## Next steps\n\n1. Add a check.\n";

    public const string Yaml = """
        pipeline: incident
        version: 1
        title: Incident
        triggers: [{ kind: manual }]
        approval_modes: [advisory]
        default_approval_mode: advisory
        concurrency: { runs: many }
        start: [draft]
        artifacts:
          incident_notes: { title: Incident notes, format: markdown, approval: auto_lock, cascade: none, input: true }
          note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }
        statuses:
          draft: { generic: active }
          done: { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: draft
            agent: { key: writer, prompt: writer }
            inputs: [incident_notes]
            output: note
            requires:
              - { input: incident_notes }
          - id: done
            title: Done
            status: done

        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A blank engine project with the notes pack and the incident pipeline.</summary>
    public static async Task<ProjectFixture> FixtureAsync(WebApplicationFactory<Program> factory)
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        await AddAsync(fixture);
        return fixture;
    }

    /// <summary>The <c>incident_notes</c> Markdown input template and the <c>incident</c> pipeline.</summary>
    public static async Task AddAsync(ProjectFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var client = fixture.Contributor.Client;
        await ProjectApi.ReadAsync<PackArtifactTemplateDto>(
            await client.PostAsJsonAsync(
                $"{UserPackApi.PackPath(fixture)}/artifacts",
                new { key = InputKey, title = "Incident notes", format = "markdown", approval = "auto_lock", cascade = "none", input = true, scope = "run" },
                Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/pipelines", new { key = PipelineKey, title = "Incident", mode = "yaml", yaml = Yaml }, Ct),
            HttpStatusCode.Created);
    }
}
