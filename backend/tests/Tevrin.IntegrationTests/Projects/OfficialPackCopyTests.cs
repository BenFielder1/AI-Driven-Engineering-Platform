using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Live;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Packs;
using Tevrin.IntegrationTests.Live;
using Tevrin.IntegrationTests.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Careers;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-624, FR-625, FR-626 (1.1.0 M131): an official pack's engine project has the builder. Reads show the official content;
/// the first saved change makes a project copy (one, however many first saves race) that keeps the official pipeline ids,
/// so new runs of the project use the copy while other projects and the official pack are unchanged;
/// <c>…/pack/discard-changes</c> follows the official pack again. A copy is never published, listed or exported. The Pack
/// page (<c>…/pack/summary</c>) summarises an official pack, a copy and a draft, and a saved change is a
/// <c>packUpdated</c> live message.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class OfficialPackCopyTests(TevrinApiFactory factory)
{
    private const string OnePage = "\nKeep the CV to one page.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PackPath(ProjectFixture fixture) => UserPackApi.PackPath(fixture);

    private Task<ProjectFixture> CareersAsync() => ProjectApi.EngineFixtureAsync(factory, CareersPack.PackId);

    private static async Task<PackAgentDto> AgentAsync(ProjectFixture fixture, string key = "cv-tailor") =>
        await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents/{key}", Ct));

    private static Task<HttpResponseMessage> EditPromptAsync(ProjectFixture fixture, PackAgentDto agent, string suffix = OnePage, ApiSession? session = null) =>
        (session ?? fixture.Contributor).Client.PutAsJsonAsync(
            $"{PackPath(fixture)}/agents/{agent.Key}", new { title = agent.Title, prompt = agent.Prompt + suffix, version = agent.Version }, Ct);

    private static async Task<PackPageDto> SummaryAsync(ProjectFixture fixture) =>
        await ProjectApi.ReadAsync<PackPageDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/summary", Ct));

    private Task<PackRecord?> CopyRowAsync(ProjectFixture fixture) =>
        ProjectApi.WithDbAsync(factory, db => db.Packs.AsNoTracking().SingleOrDefaultAsync(p => p.ProjectId == fixture.Project.Id, Ct));

    private Task<Guid?> ProjectPackAsync(ProjectFixture fixture) =>
        ProjectApi.WithDbAsync(factory, db => db.Projects.AsNoTracking().Where(p => p.Id == fixture.Project.Id).Select(p => p.PackId).SingleAsync(Ct));

    private Task<Guid> OfficialRowAsync() =>
        ProjectApi.WithDbAsync(factory, db => db.Packs.AsNoTracking().Where(p => p.Kind == PackKind.Official && p.Slug == CareersPack.PackId).Select(p => p.Id).SingleAsync(Ct));

    /// <summary>Adds and locks the careers pipeline's project-scope sources, so a run starts.</summary>
    private static async Task SeedSourcesAsync(ProjectFixture fixture)
    {
        foreach (var (key, content) in new[]
        {
            (CareersArtifacts.MasterCv, CareersFlowSamples.MasterCv), (CareersArtifacts.CandidateContact, CareersFlowSamples.Contact),
            (CareersArtifacts.SearchProfile, CareersFlowSamples.SearchProfile),
        })
        {
            var path = $"{fixture.Path}/pipelines/{CareersPack.ApplicationPipelineId}/artifacts/{key}";
            var added = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
                await fixture.Contributor.Client.PostAsJsonAsync($"{path}/versions", new { content = JsonSerializer.Deserialize<JsonElement>(content) }, Ct),
                HttpStatusCode.Created);
            await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(await fixture.Owner.Client.PostAsync($"{path}/versions/{added.Version}/lock", null, Ct));
        }
    }

    private static async Task<PipelineRunDto> StartAsync(ProjectFixture fixture) =>
        await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new
                {
                    pipelineId = CareersPack.ApplicationPipelineId,
                    approvalMode = "advisory",
                    inputs = new { job_posting = JsonSerializer.Deserialize<JsonElement>(CareersFlowSamples.Posting()) },
                },
                Ct),
            HttpStatusCode.Created);

    [Fact]
    public async Task FR624_an_official_pack_project_reads_the_official_content_with_no_copy()
    {
        using var fixture = await CareersAsync();

        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));
        var agents = await ProjectApi.ReadAsync<List<PackAgentDto>>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents", Ct));
        var pipelines = await ProjectApi.ReadAsync<List<UserPackPipelineDto>>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/pipelines", Ct));

        Assert.Equal((PackSourceDto.Official, "careers", false), (pack.Source, pack.Origin, pack.Readiness.CanPublish));
        Assert.Equal(["cover-letter-writer", "cv-tailor", "digest-writer", "fact-checker", "fit-scorer", "job-scout"], agents.Select(a => a.Key));
        Assert.Equal(["job-application", "job-digest"], pipelines.Select(p => p.Key));
        Assert.Contains(agents, a => a.Key == "cv-tailor" && a.Prompt.Length > 0);
        Assert.Null(await CopyRowAsync(fixture));
        Assert.Equal(await OfficialRowAsync(), await ProjectPackAsync(fixture));
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync(PackPath(fixture), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR624_editing_the_cv_tailor_prompt_copies_the_pack_for_that_project_only_and_its_next_run_uses_it()
    {
        using var edited = await CareersAsync();
        using var other = await CareersAsync();
        var official = factory.Services.GetRequiredService<OfficialPackContents>().Find(CareersPack.PackId)!;
        var hashBefore = official.ContentHash;

        var agent = await AgentAsync(edited);
        var saved = await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(edited, agent));

        Assert.EndsWith(OnePage, saved.Prompt, StringComparison.Ordinal);
        var copy = Assert.IsType<PackRecord>(await CopyRowAsync(edited));
        Assert.Equal((PackKind.User, await OfficialRowAsync(), (Guid?)null, hashBefore), (copy.Kind, copy.OriginPackId, copy.OriginVersionId, copy.OriginContentHash));
        Assert.Equal(copy.Id, await ProjectPackAsync(edited));
        var pack = await ProjectApi.ReadAsync<UserPackDto>(await edited.Viewer.Client.GetAsync(PackPath(edited), Ct));
        Assert.Equal((PackSourceDto.Copy, "careers"), (pack.Source, pack.Origin));
        Assert.Equal(6, pack.Counts.Agents);

        // The other project and the official pack are unchanged.
        Assert.Equal(agent.Prompt, (await AgentAsync(other)).Prompt);
        Assert.Equal(await OfficialRowAsync(), await ProjectPackAsync(other));
        Assert.Equal(hashBefore, factory.Services.GetRequiredService<OfficialPackContents>().Find(CareersPack.PackId)!.ContentHash);

        // New runs of the edited project use the copy (pinned to its draft version, keeping the official pipeline id).
        await SeedSourcesAsync(edited);
        await SeedSourcesAsync(other);
        var copied = await StartAsync(edited);
        var followed = await StartAsync(other);
        Assert.Equal(CareersPack.ApplicationPipelineId, copied.PipelineId);
        Assert.NotNull(copied.PackVersionId);
        Assert.Null(followed.PackVersionId);
        var snapshot = await ProjectApi.WithDbAsync(factory, db => db.PackVersions.AsNoTracking().Where(v => v.Id == copied.PackVersionId).Select(v => v.Snapshot).SingleAsync(Ct));
        Assert.Contains("Keep the CV to one page.", snapshot, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR624_concurrent_first_saves_make_one_copy()
    {
        using var fixture = await CareersAsync();
        var tailor = await AgentAsync(fixture);
        var scorer = await AgentAsync(fixture, "fit-scorer");

        var responses = await Task.WhenAll(EditPromptAsync(fixture, tailor), EditPromptAsync(fixture, scorer, "\nBe strict."));

        // The second save waits for the first, then finds the copy: its version is the official content's, so it is stale.
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, r.StatusCode.ToString()));
        var copies = await ProjectApi.WithDbAsync(factory, db => db.Packs.AsNoTracking().CountAsync(p => p.ProjectId == fixture.Project.Id, Ct));
        Assert.Equal(1, copies);
        var copyId = (await CopyRowAsync(fixture))!.Id;
        Assert.Equal(6, await ProjectApi.WithDbAsync(factory, db => db.PackAgents.CountAsync(a => a.PackId == copyId, Ct)));
        Assert.Equal(2, await ProjectApi.WithDbAsync(factory, db => db.PackPipelines.CountAsync(p => p.PackId == copyId, Ct)));
    }

    [Fact]
    public async Task FR624_a_failed_first_save_makes_no_copy()
    {
        using var fixture = await CareersAsync();
        var agent = await AgentAsync(fixture);

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PutAsJsonAsync($"{PackPath(fixture)}/agents/cv-tailor", new { title = "", prompt = agent.Prompt, version = agent.Version }, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await EditPromptAsync(fixture, agent, session: fixture.Viewer), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);

        Assert.Null(await CopyRowAsync(fixture));
        Assert.Equal(await OfficialRowAsync(), await ProjectPackAsync(fixture));
    }

    [Fact]
    public async Task FR624_discard_changes_follows_the_official_pack_again_and_a_stale_version_is_CONFLICT()
    {
        using var fixture = await CareersAsync();
        await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(fixture, await AgentAsync(fixture)));
        var page = await SummaryAsync(fixture);
        var discard = $"{PackPath(fixture)}/discard-changes";

        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(discard, new { version = page.Version!.Value + 1 }, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync( // it deletes the Owner's secrets, so it is the Owner's
            await fixture.Contributor.Client.PostAsJsonAsync(discard, new { version = page.Version }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        using (var pat = ApiSession.BearerClient(factory, await Apps.AppAccessApi.PatAsync(fixture.Owner)))
        {
            // Like the secret routes, a browser session only: a personal access token can't delete the secrets.
            await Problems.AssertAsync(await pat.PostAsJsonAsync(discard, new { version = page.Version }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        }


        // Someone else's later edit is a new version of the copy: a discard from the earlier page is stale.
        await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(fixture, await AgentAsync(fixture, "fit-scorer"), "\nBe strict."));
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(discard, new { version = page.Version }, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        page = await SummaryAsync(fixture);
        var discarded = await ProjectApi.ReadAsync<PackPageDto>(await fixture.Owner.Client.PostAsJsonAsync(discard, new { version = page.Version }, Ct));

        Assert.Equal((PackSourceDto.Official, (PackCopyDto?)null), (discarded.Source, discarded.Copy));
        Assert.Equal(await OfficialRowAsync(), await ProjectPackAsync(fixture));
        Assert.DoesNotContain(OnePage.Trim(), (await AgentAsync(fixture)).Prompt, StringComparison.Ordinal);
        var row = Assert.IsType<PackRecord>(await CopyRowAsync(fixture)); // kept, with its pinned versions
        Assert.Equal(((Guid?)null, (string?)null, (string?)null), (row.OriginPackId, row.OriginContentHash, row.OriginContent));
        Assert.Equal(0, await ProjectApi.WithDbAsync(factory, db => db.PackAgents.CountAsync(a => a.PackId == row.Id, Ct)));
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(discard, new { version = page.Version }, Ct), HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);

        // A later first save fills the same row again.
        await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(fixture, await AgentAsync(fixture)));
        Assert.Equal(row.Id, await ProjectPackAsync(fixture));
    }

    [Fact]
    public async Task FR624_a_first_save_that_would_leave_a_copy_that_cant_run_is_refused_and_keeps_nothing()
    {
        using var fixture = await CareersAsync();
        var pipeline = await ProjectApi.ReadAsync<UserPackPipelineDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/pipelines/job-digest", Ct));

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PutAsJsonAsync(
                $"{PackPath(fixture)}/pipelines/job-digest",
                new { title = pipeline.Title, mode = "yaml", yaml = pipeline.Yaml!.Replace("compute: digest-stats", "compute: no-such-rule", StringComparison.Ordinal), version = pipeline.Version },
                Ct),
            HttpStatusCode.Conflict, ErrorCodes.PackInvalid);

        Assert.Null(await CopyRowAsync(fixture));
        Assert.Equal(await OfficialRowAsync(), await ProjectPackAsync(fixture));
    }

    [Fact]
    public async Task FR624_a_pipeline_the_copy_deleted_is_NOT_FOUND_not_the_official_one()
    {
        using var fixture = await CareersAsync();
        await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(fixture, await AgentAsync(fixture)));
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Contributor.Client.DeleteAsync($"{PackPath(fixture)}/pipelines/{CareersPack.DigestPipelineId}", Ct)).StatusCode);

        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs", new { pipelineId = CareersPack.DigestPipelineId, approvalMode = "advisory" }, Ct),
            HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-schedules", new { pipelineId = CareersPack.DigestPipelineId, cron = "0 6 * * 1", timezone = "Europe/London" }, Ct),
            HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR625_an_official_pack_and_its_copy_are_never_published_listed_or_exported()
    {
        using var fixture = await CareersAsync();
        async Task AssertNotPublishableAsync()
        {
            await Problems.AssertAsync(
                await fixture.Owner.Client.PostAsJsonAsync($"{PackPath(fixture)}/versions", new { version = "1.0.0", notes = "First.", slug = "my-careers" }, Ct),
                HttpStatusCode.Conflict, ErrorCodes.PackNotPublishable);
            await Problems.AssertAsync(await fixture.Owner.Client.GetAsync($"{PackPath(fixture)}/listing", Ct), HttpStatusCode.Conflict, ErrorCodes.PackNotPublishable);
            await Problems.AssertAsync(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/export", Ct), HttpStatusCode.Conflict, ErrorCodes.PackNotPublishable);

            // §4.131: invites stay as 1.0.0 §4.109 had them for a project that isn't on a pack of its own.
            await Problems.AssertAsync(await fixture.Owner.Client.GetAsync($"{PackPath(fixture)}/invites", Ct), HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
        }

        await AssertNotPublishableAsync();
        await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(fixture, await AgentAsync(fixture)));
        await AssertNotPublishableAsync();
        var copy = Assert.IsType<PackRecord>(await CopyRowAsync(fixture));
        Assert.Equal(0, await ProjectApi.WithDbAsync(factory, db => db.PackVersions.CountAsync(v => v.PackId == copy.Id && v.State != PackVersionState.Draft, Ct)));
    }

    [Fact]
    public async Task FR626_the_pack_page_summarises_an_official_pack_its_copy_and_a_draft()
    {
        using var fixture = await CareersAsync();

        var official = await SummaryAsync(fixture);
        Assert.Equal((PackSourceDto.Official, (uint?)null, (PackDraftStatusDto?)null), (official.Source, official.Version, official.Draft));
        Assert.Equal(["job-application", "job-digest"], official.Pipelines.Select(p => p.Key));
        Assert.All(official.Pipelines, p => Assert.NotEmpty(p.Graph!.Nodes));
        Assert.Contains(official.Agents, a => a.Key == "cv-tailor" && a.Writes.Contains("tailored_cv"));
        Assert.NotEmpty(official.Gates);
        Assert.Contains(official.Inputs, i => i.Key == "job_posting");
        Assert.All(official.Rules, r => Assert.NotEmpty(r.Words));

        await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(fixture, await AgentAsync(fixture)));
        var copy = await SummaryAsync(fixture);
        Assert.Equal(PackSourceDto.Copy, copy.Source);
        Assert.NotNull(copy.Version);
        Assert.Equal(("careers", false), (copy.Copy!.OriginSlug, copy.Copy.NewerOriginAvailable));
        Assert.Equal([new PackComponentDifferenceDto("agent", "cv-tailor", PackComponentChange.Changed)], copy.Copy.Differences);
        Assert.Empty(copy.Copy.OriginUpdates);
        Assert.True(copy.Draft!.CanRun, string.Join("; ", copy.Draft.Missing));

        // As if the copy had been made before Tevrin changed the fit scorer's prompt: its starting content and its row have
        // the older prompt and hash. The banner then tells the project's own edit from Tevrin's update.
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            var row = await db.Packs.SingleAsync(p => p.ProjectId == fixture.Project.Id, Ct);
            var start = OfficialPackCopy.ReadBase(row.OriginContent)!;
            row.OriginContent = OfficialPackCopy.WriteBase(start with
            {
                Agents = [.. start.Agents.Select(a => a.Key == "fit-scorer" ? a with { Prompt = "An older prompt." } : a)],
            });
            row.OriginContentHash = new string('0', 64);
            await db.PackAgents.Where(a => a.PackId == row.Id && a.Key == "fit-scorer").ExecuteUpdateAsync(s => s.SetProperty(a => a.Prompt, "An older prompt."), Ct);
            await db.SaveChangesAsync(Ct);
        });
        var updated = (await SummaryAsync(fixture)).Copy!;
        Assert.True(updated.NewerOriginAvailable);
        Assert.Equal([new PackComponentDifferenceDto("agent", "cv-tailor", PackComponentChange.Changed)], updated.Differences);
        Assert.Equal([new PackComponentDifferenceDto("agent", "fit-scorer", PackComponentChange.Changed)], updated.OriginUpdates);

        using var blank = await UserPackApi.BlankFixtureAsync(factory);
        var draft = await SummaryAsync(blank);
        Assert.Equal((PackSourceDto.Own, (PackCopyDto?)null), (draft.Source, draft.Copy));
        Assert.Contains("Add a pipeline: the pack has none yet.", draft.Draft!.Missing);

        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync($"{PackPath(fixture)}/summary", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{PackPath(fixture)}/summary", Ct)).StatusCode);
        using var sdlc = await ProjectApi.FixtureAsync(factory);
        await Problems.AssertAsync(
            await sdlc.Owner.Client.GetAsync($"/api/engine-projects/{sdlc.Project.Id}/pack/summary", Ct), HttpStatusCode.Conflict, ErrorCodes.ProjectKindMismatch);
    }

    [Fact]
    public async Task FR626_a_saved_change_is_a_packUpdated_message_to_the_projects_members()
    {
        using var fixture = await CareersAsync();
        await using var live = await LiveClient.ConnectAsync(factory, fixture.Viewer);
        var updates = Channel.CreateUnbounded<JsonElement>();
        live.Connection.On<JsonElement>(ProjectsHub.PackUpdatedMethod, m => updates.Writer.TryWrite(m));
        await live.JoinAsync(fixture.Project.Id);

        await ProjectApi.ReadAsync<PackAgentDto>(await EditPromptAsync(fixture, await AgentAsync(fixture)));

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        wait.CancelAfter(TimeSpan.FromSeconds(5));
        var message = await updates.Reader.ReadAsync(wait.Token);
        Assert.Equal(fixture.Project.Id, message.GetProperty("projectId").GetGuid());
        Assert.Equal(("agent", "cv-tailor", "updated", true), (
            message.GetProperty("component").GetString(), message.GetProperty("key").GetString(),
            message.GetProperty("change").GetString(), message.GetProperty("copied").GetBoolean()));
        Assert.False(message.TryGetProperty("prompt", out _));
    }
}
