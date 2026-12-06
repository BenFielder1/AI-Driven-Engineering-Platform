using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-453, FR-454, FR-458, FR-462 (1.0.0 M90): <c>…/pack/import</c> and <c>…/pack/export</c>, and the flow rules on the
/// flows endpoints. An export imported into a blank project pins the same snapshot hash; a bad upload changes nothing;
/// replacing components needs <c>confirm=true</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class UserPackTransferTests(TevrinApiFactory factory)
{
    private static readonly string[] GhostPanel = ["writer", "ghost"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PackPath(ProjectFixture fixture) => UserPackApi.PackPath(fixture);

    [Fact]
    public async Task FR462_an_export_imported_into_a_blank_project_has_the_same_snapshot_hash()
    {
        using var source = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(source);
        await ProjectApi.ReadAsync<PackFlowDto>(
            await source.Contributor.Client.PostAsJsonAsync(
                $"{PackPath(source)}/flows",
                new { key = "drafts", title = "Drafts", kind = "variants", config = new { agent = "writer", count = 2, select = "gate" } },
                Ct),
            HttpStatusCode.Created);

        var export = await source.Viewer.Client.GetAsync($"{PackPath(source)}/export", Ct);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("application/zip", export.Content.Headers.ContentType?.MediaType);
        var zip = await export.Content.ReadAsByteArrayAsync(Ct);

        using var target = await UserPackApi.BlankFixtureAsync(factory);
        var imported = await ProjectApi.ReadAsync<PackImportResultDto>(await ImportAsync(target, ("pack.tevrin-pack.zip", zip)));

        Assert.Equal(
            ["agent writer", "artifact note", "flow drafts", "pipeline notes"],
            imported.Added.Select(c => $"{c.Kind} {c.Key}").Order(StringComparer.Ordinal));
        Assert.Empty(imported.Replaced);
        Assert.Equal(new UserPackCountsDto(1, 1, 0, 1, 1, 0, 0), imported.Pack.Counts);
        var first = await ProjectApi.ReadAsync<PipelineRunDto>(await UserPackApi.StartAsync(source), HttpStatusCode.Created);
        var second = await ProjectApi.ReadAsync<PipelineRunDto>(await UserPackApi.StartAsync(target), HttpStatusCode.Created);
        var hashes = await ProjectApi.WithDbAsync(factory, db => db.PackVersions.AsNoTracking()
            .Where(v => v.Id == first.PackVersionId || v.Id == second.PackVersionId)
            .Select(v => v.ContentHash)
            .ToListAsync(Ct));
        Assert.Equal(2, hashes.Count);
        Assert.Equal(hashes[0], hashes[1]);
    }

    [Fact]
    public async Task FR462_4_103_a_zip_with_a_3_MB_file_an_unknown_type_and_a_dotdot_path_is_IMPORT_INVALID_with_three_problems_and_changes_nothing()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var zip = Zip(
            ("agents/writer.md", "---\ntitle: Writer\n---\nWrite a note."),
            ("agents/big.md", new string('a', 3 * 1024 * 1024)),
            ("notes.txt", "hello"),
            ("../x", "x"));

        var problem = await Problems.AssertAsync(await ImportAsync(fixture, ("pack.zip", zip)), HttpStatusCode.BadRequest, ErrorCodes.ImportInvalid);

        Assert.Equal(["agents/big.md", "notes.txt", "../x"], problem.GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("path").GetString()));
        var pack = await ProjectApi.ReadAsync<UserPackDto>(await fixture.Viewer.Client.GetAsync(PackPath(fixture), Ct));
        Assert.Equal(new UserPackCountsDto(0, 0, 0, 0, 0, 0, 0), pack.Counts);
    }

    [Fact]
    public async Task FR462_FR453_replacing_a_component_is_CONFLICT_listing_it_until_confirmed_then_a_changed_prompt_goes_up_by_one()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        var file = ("writer.md", Encoding.UTF8.GetBytes("---\ntitle: Writer v2\n---\nWrite a longer note."));

        var problem = await Problems.AssertAsync(await ImportAsync(fixture, file), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Equal("confirm_replace", problem.GetProperty("reason").GetString());
        var replaces = Assert.Single(problem.GetProperty("replaces").EnumerateArray());
        Assert.Equal(("agent", "writer"), (replaces.GetProperty("kind").GetString(), replaces.GetProperty("key").GetString()));
        var unchanged = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents/writer", Ct));
        Assert.Equal(("Writer", 1), (unchanged.Title, unchanged.PromptVersion));

        var imported = await ProjectApi.ReadAsync<PackImportResultDto>(await ImportAsync(fixture, file, confirm: true));

        Assert.Equal([new PackComponentRefDto("agent", "writer")], imported.Replaced);
        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/agents/writer", Ct));
        Assert.Equal(("Writer v2", "Write a longer note.", 2), (agent.Title, agent.Prompt, agent.PromptVersion));
    }

    [Fact]
    public async Task FR462_4_103_an_import_past_the_pipeline_limit_is_LIMIT_EXCEEDED_and_changes_nothing()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var files = Enumerable.Range(1, 6).Select(i => ($"p{i}.pipeline.yaml", Encoding.UTF8.GetBytes($"pipeline: p{i}\ntitle: P{i}\n"))).ToArray();

        var problem = await Problems.AssertAsync(await ImportAsync(fixture, files), HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);

        Assert.Equal("pipelines", problem.GetProperty("reason").GetString());
        Assert.Equal(0, await ProjectApi.WithDbAsync(factory, db => db.PackPipelines.CountAsync(p => p.PackId == fixture.Project.Pack!.Id, Ct)));
    }

    [Fact]
    public async Task FR462_a_Viewer_exports_but_cant_import_an_outsider_gets_404_and_anonymous_401()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var file = ("writer.md", Encoding.UTF8.GetBytes("---\ntitle: Writer\n---\nWrite."));

        Assert.Equal(HttpStatusCode.OK, (await fixture.Viewer.Client.GetAsync($"{PackPath(fixture)}/export", Ct)).StatusCode);
        await Problems.AssertAsync(await ImportAsync(fixture, file, client: fixture.Viewer.Client), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync($"{PackPath(fixture)}/export", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await ImportAsync(fixture, file, client: fixture.Outsider.Client), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{PackPath(fixture)}/export", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR458_a_flow_naming_an_unknown_agent_is_VALIDATION_and_an_agent_a_flow_uses_cant_be_deleted()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        var client = fixture.Contributor.Client;

        var invalid = await Problems.AssertAsync(
            await client.PostAsJsonAsync(
                $"{PackPath(fixture)}/flows",
                new { key = "panel", title = "Panel", kind = "ensemble", config = new { agents = GhostPanel, aggregator = "writer" } },
                Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        Assert.True(invalid.GetProperty("errors").TryGetProperty("config.agents[1]", out _), invalid.ToString());

        await ProjectApi.ReadAsync<PackFlowDto>(
            await client.PostAsJsonAsync(
                $"{PackPath(fixture)}/flows",
                new { key = "drafts", title = "Drafts", kind = "variants", config = new { agent = "writer", count = 2, select = "gate" } },
                Ct),
            HttpStatusCode.Created);
        var conflict = await Problems.AssertAsync(await client.DeleteAsync($"{PackPath(fixture)}/agents/writer", Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);

        Assert.Contains("flow drafts", conflict.GetProperty("details").EnumerateArray().Select(d => d.GetString()));
    }

    private static Task<HttpResponseMessage> ImportAsync(ProjectFixture fixture, (string Name, byte[] Bytes) file, bool confirm = false, HttpClient? client = null) =>
        ImportAsync(fixture, [file], confirm, client);

    private static async Task<HttpResponseMessage> ImportAsync(
        ProjectFixture fixture, (string Name, byte[] Bytes)[] files, bool confirm = false, HttpClient? client = null)
    {
        using var form = new MultipartFormDataContent();
        foreach (var (name, bytes) in files)
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "files", name);
        }

        return await (client ?? fixture.Contributor.Client).PostAsync($"{PackPath(fixture)}/import{(confirm ? "?confirm=true" : string.Empty)}", form, Ct);
    }

    private static byte[] Zip(params (string Path, string Text)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, text) in entries)
            {
                using var stream = archive.CreateEntry(path, CompressionLevel.Optimal).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return buffer.ToArray();
    }
}
