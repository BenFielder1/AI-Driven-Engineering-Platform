using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.ConsumerApi.Runs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.IntegrationTests.Pipelines;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.ConsumerApi;

/// <summary>
/// FR-526 (1.0.0, M106), D-1.0.0-81: through the consumer API an app sends a Markdown run input as a JSON string, at
/// start (<c>inputs</c>) or as the <c>value</c> of a submitted input; the artefact's version 1 is the text exactly, and an
/// object is <c>INPUT_INVALID</c>. The API's job worker is off in tests: the run's driver job is run here to make it wait.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ConsumerMarkdownInputTests(TevrinApiFactory api) : IAsyncLifetime
{
    private static readonly int[] OneTwo = [1, 2];

    private TevrinConsumerApiFactory _consumer = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _consumer = new TevrinConsumerApiFactory(api.ConnectionString);
        _client = _consumer.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _consumer.DisposeAsync();
    }

    private sealed record Granted(ProjectFixture Fixture, ApiSession Owner, string Slug, string Token) : IDisposable
    {
        public string Pipeline => $"{Slug}.{MarkdownInputPack.PipelineKey}";

        public void Dispose()
        {
            Fixture.Dispose();
            Owner.Dispose();
        }
    }

    /// <summary>The published notes pack with the incident pipeline, an app with access and the fake LLM bound, and a token
    /// with the pack's scope.</summary>
    private async Task<Granted> GrantedAsync()
    {
        var (fixture, slug) = await PublishedAsync(api, build: MarkdownInputPack.AddAsync);
        var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        using var put = await owner.Client.PutAsJsonAsync($"/api/apps/{app.App.Id}/llm", new { provider = "fake", model = "fake-model" }, Ct);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        return new Granted(fixture, owner, slug, TevrinConsumerApiFactory.Mint(app.App.ClientId, [ScopeRequestRules.PackScope(slug)]));
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, string? body = null)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return _client.SendAsync(request, Ct);
    }

    private Task<HttpResponseMessage> StartAsync(Granted g, object? notes) =>
        SendAsync(
            HttpMethod.Post,
            $"/v1/workflows/{g.Slug}/runs",
            g.Token,
            JsonSerializer.Serialize(new
            {
                pipeline = g.Pipeline,
                approvalMode = "advisory",
                inputs = notes is null ? null : new Dictionary<string, object> { [MarkdownInputPack.InputKey] = notes },
            }));

    private async Task<PipelineArtifactVersionDto> VersionOneAsync(Granted g, Guid runId) =>
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await SendAsync(HttpMethod.Get, $"/v1/runs/{runId}/artifacts/{MarkdownInputPack.InputKey}/versions/1", g.Token));

    [Fact]
    public async Task FR526_a_Markdown_string_at_start_is_201_and_stored_exactly_and_an_object_or_an_array_is_INPUT_INVALID()
    {
        using var g = await GrantedAsync();

        foreach (var value in new object[] { new { a = 1 }, OneTwo })
        {
            using var refused = await StartAsync(g, value);
            var problem = await Problems.AssertAsync(refused, HttpStatusCode.BadRequest, ErrorCodes.InputInvalid);
            Assert.Contains(problem.GetProperty("details").EnumerateArray(), d => d.GetString() == MarkdownInputPack.NotAStringDetail);
        }

        Assert.Empty((await ProjectApi.ReadAsync<ConsumerRunListDto>(await SendAsync(HttpMethod.Get, $"/v1/workflows/{g.Slug}/runs", g.Token))).Items);

        using var started = await StartAsync(g, MarkdownInputPack.Notes);
        var run = await ProjectApi.ReadAsync<ConsumerRunDto>(started, HttpStatusCode.Created);

        var version = await VersionOneAsync(g, run.Id);
        Assert.Equal((MarkdownInputPack.InputKey, MarkdownInputPack.Notes), (version.Key, version.Content));
    }

    [Fact]
    public async Task FR526_a_run_waiting_on_its_Markdown_continues_when_the_value_is_submitted()
    {
        using var g = await GrantedAsync();
        using var started = await StartAsync(g, null);
        var run = await ProjectApi.ReadAsync<ConsumerRunDto>(started, HttpStatusCode.Created);
        var projectId = await ProjectApi.WithDbAsync(api, db => db.PipelineRuns.AsNoTracking().Where(r => r.Id == run.Id).Select(r => r.ProjectId).SingleAsync(Ct));
        await FixtureLinearApp.DriveAsync(api, projectId);
        var waiting = await ProjectApi.ReadAsync<ConsumerRunDto>(await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}", g.Token));
        Assert.Equal(GenericRunStatus.WaitingOnInput, waiting.Status);

        var inputPath = $"/v1/runs/{run.Id}/inputs/{MarkdownInputPack.InputKey}";
        foreach (var value in new object[] { new { a = 1 }, OneTwo })
        {
            using var refused = await SendAsync(HttpMethod.Post, inputPath, g.Token, JsonSerializer.Serialize(new { value }));
            await Problems.AssertAsync(refused, HttpStatusCode.BadRequest, ErrorCodes.InputInvalid);
        }

        using var submitted = await SendAsync(HttpMethod.Post, inputPath, g.Token, JsonSerializer.Serialize(new { value = MarkdownInputPack.Notes }));
        var resumed = await ProjectApi.ReadAsync<ConsumerRunDto>(submitted);
        Assert.NotEqual(GenericRunStatus.WaitingOnInput, resumed.Status);
        Assert.Equal(GenericRunStatus.Active, (await ProjectApi.WithDbAsync(api, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct))).Status);
        Assert.Equal(MarkdownInputPack.Notes, (await VersionOneAsync(g, run.Id)).Content);
    }
}
