using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Live;
using Tevrin.Api.Features.Packs;
using Tevrin.ConsumerApi.Runs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Api;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Live;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.ConsumerApi;

/// <summary>
/// FR-492, FR-493, FR-500, FR-524, §4.113, §8 (1.0.0, M103 review): who sees a pack's content in an app's workspace,
/// concurrent idempotent starts, cursor paging, a missing consumer secret, and another app's run on every run route.
/// The API's job worker is off in tests; agent runs are added to the database where a test needs one.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ConsumerRunVisibilityTests(TevrinApiFactory api) : IAsyncLifetime
{
    private const string Prompt = "Write a short note.";

    private const string ToolHost = "api.acme.test";

    private static readonly string[] IdOnly = ["id"];

    private static readonly string[] ToolHosts = [ToolHost];

    private static readonly string[] LookupTool = ["lookup"];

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

    private sealed record Granted(ProjectFixture Fixture, string Slug, ApiSession Owner, Guid AppId, string Token);

    /// <summary>A published pack (with <paramref name="build"/>), an app of <paramref name="owner"/> (a new user when
    /// <c>null</c>) granted it, with the keyless fake LLM bound, and a token with the pack's scope.</summary>
    private async Task<Granted> GrantedAsync(Func<ProjectFixture, ApiSession>? owner = null, Func<ProjectFixture, Task>? build = null)
    {
        var (fixture, slug) = await PublishedAsync(api, build: build);
        var session = owner?.Invoke(fixture) ?? await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(session);
        await GrantAsync(session, app.App.Id, slug);
        using var put = await session.Client.PutAsJsonAsync($"/api/apps/{app.App.Id}/llm", new { provider = "fake", model = "fake-model" }, Ct);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        return new Granted(fixture, slug, session, app.App.Id, TevrinConsumerApiFactory.Mint(app.App.ClientId, [ScopeRequestRules.PackScope(slug)]));
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, string? body = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add(RunEndpoints.IdempotencyKeyHeader, idempotencyKey);
        }

        return _client.SendAsync(request, Ct);
    }

    private static string StartBody(string slug, string? subject = null) =>
        JsonSerializer.Serialize(new { pipeline = $"{slug}.notes", approvalMode = "advisory", subject });

    private async Task<ConsumerRunDto> StartAsync(Granted g, string? subject = null)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug, subject));
        return await ProjectApi.ReadAsync<ConsumerRunDto>(response, HttpStatusCode.Created);
    }

    /// <summary>A failed agent run of the run, as the runner records it: the rendered prompt as its input, and an error
    /// whose detail names the tool's host.</summary>
    private async Task SeedAgentRunAsync(Guid runId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var run = await db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct);
        db.AgentRuns.Add(new AgentRun
        {
            ProjectId = run.ProjectId,
            PipelineRunId = run.Id,
            Agent = "writer",
            AgentKey = "writer",
            Stage = "draft",
            Provider = LlmProvider.Fake,
            Model = "fake-model",
            PromptVersion = "writer@1",
            Input = $"SYSTEM: {Prompt}",
            Output = """{"text":"A note."}""", // jsonb: the runners' {"text": …} envelope
            Status = AgentRunStatus.Failed,
            Error = $"HTTP_TOOL_FAILED: GET https://{ToolHost}/customers/1 answered 500",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>The notes pipeline's writer may call a tool that sends a consumer secret (CRM_TOKEN) to the tool host.</summary>
    private static async Task WithConsumerSecretToolAsync(ProjectFixture fixture)
    {
        var path = UserPackApi.PackPath(fixture);
        await ProjectApi.ReadAsync<PackToolDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{path}/tools", new
            {
                key = "lookup",
                title = "Lookup",
                description = "Looks up a customer.",
                inputSchema = new { type = "object", properties = new { id = new { type = "string" } }, required = IdOnly },
                method = "GET",
                url = $"https://{ToolHost}/customers/{{id}}",
                headers = new Dictionary<string, string> { ["Authorization"] = "Bearer {{secret.CRM_TOKEN}}" },
            }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackSecretDto>(await fixture.Owner.Client.PatchAsJsonAsync(
            $"{path}/secrets/CRM_TOKEN", new { description = "Your CRM token", providedBy = "consumer" }, Ct));
        var writer = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Contributor.Client.GetAsync($"{path}/agents/writer", Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Contributor.Client.PutAsJsonAsync(
            $"{path}/agents/writer", new { title = writer.Title, description = writer.Description, prompt = writer.Prompt, tools = LookupTool, version = writer.Version }, Ct));
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Contributor.Client.DeleteAsync($"{path}/pipelines/notes", Ct)).StatusCode);
        var yaml = UserPackApi.Yaml.Replace("agent: { key: writer, prompt: writer }", "agent: { key: writer, prompt: writer, tools: [lookup] }", StringComparison.Ordinal);
        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{path}/pipelines", new { key = "notes", title = "Notes", mode = "yaml", yaml }, Ct),
            HttpStatusCode.Created);
    }

    private static async Task<string> TextAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    [Fact]
    public async Task FR500_S8_an_app_owner_who_didnt_publish_the_pack_never_reads_its_prompts_or_tool_details()
    {
        // The writer has a tool on ToolHost (with a consumer secret the app provides), so a leak of the tool's details into
        // the definition or graph would fail the assertions below.
        var g = await GrantedAsync(build: WithConsumerSecretToolAsync);
        using (g.Fixture)
        using (g.Owner)
        {
            using (var secret = await g.Owner.Client.PutAsJsonAsync(
                $"/api/apps/{g.AppId}/access/{g.Slug}/secrets/CRM_TOKEN", new { value = "crm-token-1234", confirmHosts = ToolHosts }, Ct))
            {
                Assert.Equal(HttpStatusCode.OK, secret.StatusCode);
            }

            var run = await StartAsync(g);
            await SeedAgentRunAsync(run.Id);
            var engineRun = await ProjectApi.ReadAsync<PipelineRunDto>(await g.Owner.Client.GetAsync($"/api/pipeline-runs/{run.Id}", Ct));

            var replay = await TextAsync(g.Owner.Client, $"/api/pipeline-runs/{run.Id}/replay");
            var timeline = await TextAsync(g.Owner.Client, $"/api/pipeline-runs/{run.Id}/timeline");
            var definition = await TextAsync(
                g.Owner.Client, $"/api/pipelines/{engineRun.PipelineId}/definitions/{engineRun.DefinitionHash}?projectId={engineRun.ProjectId}");
            var graph = await TextAsync(
                g.Owner.Client, $"/api/pipelines/{engineRun.PipelineId}/definitions/{engineRun.DefinitionHash}/graph?projectId={engineRun.ProjectId}");
            foreach (var shown in new[] { replay, timeline, definition, graph })
            {
                Assert.DoesNotContain(Prompt, shown, StringComparison.Ordinal);
                Assert.DoesNotContain(ToolHost, shown, StringComparison.Ordinal);
            }

            Assert.Contains("HTTP_TOOL_FAILED", replay, StringComparison.Ordinal);
            using var stats = await g.Owner.Client.GetAsync($"/api/pipelines/{engineRun.PipelineId}/prompt-stats?projectId={engineRun.ProjectId}", Ct);
            await Problems.AssertAsync(stats, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }
    }

    [Fact]
    public async Task FR500_S8_a_member_of_the_packs_project_and_an_admin_read_the_prompt_in_the_replay()
    {
        // The app belongs to a Viewer of the authoring project: their team's own pack.
        var g = await GrantedAsync(owner: f => f.Viewer);
        using (g.Fixture)
        {
            var run = await StartAsync(g);
            await SeedAgentRunAsync(run.Id);

            var replay = await TextAsync(g.Owner.Client, $"/api/pipeline-runs/{run.Id}/replay");
            Assert.Contains(Prompt, replay, StringComparison.Ordinal);
            Assert.Contains(ToolHost, replay, StringComparison.Ordinal);

            using var admin = await ApiSession.AdminAsync(api);
            Assert.Contains(Prompt, await TextAsync(admin.Client, $"/api/pipeline-runs/{run.Id}/replay"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FR500_FR360_an_external_action_gate_hides_its_handler_and_request_body_from_an_owner_who_didnt_publish_the_pack()
    {
        const string RequestBody = """{"crmTicket":"acme-secret-shape"}""";
        var g = await GrantedAsync();
        using (g.Fixture)
        using (g.Owner)
        {
            var run = await StartAsync(g);
            Guid gateId;
            await using (var scope = api.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
                var stored = await db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct);
                var gate = db.ApprovalGates.Add(new ApprovalGate
                {
                    ProjectId = stored.ProjectId,
                    PipelineRunId = stored.Id,
                    Type = EngineGates.ExternalAction,
                    Status = GateStatus.Pending,
                    CreatedAt = DateTimeOffset.UtcNow,
                    Payload = ExternalActionRules.GatePayload("crm.submit", "draft", Guid.NewGuid(), Guid.NewGuid(), RequestBody),
                }).Entity;
                await db.SaveChangesAsync(Ct);
                gateId = gate.Id;
            }

            var gates = await TextAsync(g.Owner.Client, $"/api/pipeline-runs/{run.Id}/gates");
            var inbox = await TextAsync(g.Owner.Client, "/api/pipeline-gates");
            foreach (var shown in new[] { gates, inbox })
            {
                Assert.Contains(gateId.ToString(), shown, StringComparison.Ordinal);
                Assert.DoesNotContain("crm.submit", shown, StringComparison.Ordinal);
                Assert.DoesNotContain("acme-secret-shape", shown, StringComparison.Ordinal);
            }

            // The pack's own team still sees what the gate would send (FR-360).
            using var admin = await ApiSession.AdminAsync(api);
            Assert.Contains("crm.submit", await TextAsync(admin.Client, $"/api/pipeline-runs/{run.Id}/gates"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FR500_FR360_the_gateUpdated_live_message_of_an_app_workspace_has_no_handler_or_request_body()
    {
        var g = await GrantedAsync();
        using (g.Fixture)
        using (g.Owner)
        {
            var run = await StartAsync(g);
            var projectId = await ProjectApi.WithDbAsync(api, db => db.PipelineRuns.AsNoTracking().Where(r => r.Id == run.Id).Select(r => r.ProjectId).SingleAsync(Ct));

            // The project's whole group gets the same message: even an admin, who may read the pack, gets it redacted (and
            // refetches the gate through the REST routes).
            using var admin = await ApiSession.AdminAsync(api);
            await using var live = await LiveClient.ConnectAsync(api, admin);
            var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            live.Connection.On<JsonElement>(ProjectsHub.GateUpdatedMethod, m => received.TrySetResult(m));
            await live.JoinAsync(projectId);

            await using (var scope = api.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
                var gate = db.ApprovalGates.Add(new ApprovalGate
                {
                    ProjectId = projectId,
                    PipelineRunId = run.Id,
                    Type = EngineGates.ExternalAction,
                    Status = GateStatus.Pending,
                    CreatedAt = DateTimeOffset.UtcNow,
                    Payload = ExternalActionRules.GatePayload("crm.submit", "draft", Guid.NewGuid(), Guid.NewGuid(), """{"crmTicket":"acme-secret-shape"}"""),
                }).Entity;
                db.AddEvent(EventTypes.GateCreated, projectId, new { gateId = gate.Id }, "system", DateTimeOffset.UtcNow);
                await db.SaveChangesAsync(Ct);
            }

            var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            var text = message.GetRawText();
            Assert.DoesNotContain("crm.submit", text, StringComparison.Ordinal);
            Assert.DoesNotContain("acme-secret-shape", text, StringComparison.Ordinal);
            Assert.Equal(PipelineGatePayloadDto.ExternalHandlerKind, message.GetProperty("payload").GetProperty("kind").GetString());
        }
    }

    [Fact]
    public async Task FR493_the_consumer_timeline_has_no_prompt_model_or_tool_host_of_a_recorded_agent_run()
    {
        var g = await GrantedAsync();
        using (g.Fixture)
        using (g.Owner)
        {
            var run = await StartAsync(g);
            await SeedAgentRunAsync(run.Id);

            using var response = await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}/timeline", g.Token);
            var timeline = await response.Content.ReadAsStringAsync(Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("HTTP_TOOL_FAILED", timeline, StringComparison.Ordinal);
            Assert.DoesNotContain(Prompt, timeline, StringComparison.Ordinal);
            Assert.DoesNotContain(ToolHost, timeline, StringComparison.Ordinal);
            Assert.DoesNotContain("fake-model", timeline, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FR492_S4_113_two_concurrent_identical_requests_with_one_key_start_one_run()
    {
        var g = await GrantedAsync();
        using (g.Fixture)
        using (g.Owner)
        {
            var body = StartBody(g.Slug, "u-1");
            var responses = await Task.WhenAll(
                SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, body, "same"),
                SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, body, "same"));
            var runs = new List<ConsumerRunDto>();
            foreach (var response in responses)
            {
                using (response)
                {
                    Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"Unexpected {response.StatusCode}.");
                    runs.Add(await ProjectApi.ReadAsync<ConsumerRunDto>(response, response.StatusCode));
                }
            }

            Assert.Single(runs.Select(r => r.Id).Distinct());
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            await using var scope = api.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            var workspaces = db.AppWorkspaces.Where(w => w.AppId == g.AppId).Select(w => w.ProjectId);
            Assert.Equal(1, await db.PipelineRuns.CountAsync(r => workspaces.Contains(r.ProjectId), Ct));
        }
    }

    [Fact]
    public async Task FR493_runs_list_newest_first_and_page_with_next_cursor()
    {
        var g = await GrantedAsync();
        using (g.Fixture)
        using (g.Owner)
        {
            var first = await StartAsync(g);
            var second = await StartAsync(g);
            var third = await StartAsync(g);

            var page1 = await ProjectApi.ReadAsync<ConsumerRunListDto>(await SendAsync(HttpMethod.Get, $"/v1/workflows/{g.Slug}/runs?limit=2", g.Token));
            Assert.Equal([third.Id, second.Id], page1.Items.Select(r => r.Id));
            Assert.NotNull(page1.NextCursor);

            var page2 = await ProjectApi.ReadAsync<ConsumerRunListDto>(
                await SendAsync(HttpMethod.Get, $"/v1/workflows/{g.Slug}/runs?limit=2&cursor={Uri.EscapeDataString(page1.NextCursor!)}", g.Token));
            Assert.Equal([first.Id], page2.Items.Select(r => r.Id));
            Assert.Null(page2.NextCursor);
        }
    }

    [Fact]
    public async Task FR524_a_missing_consumer_secret_is_409_SECRET_REQUIRED_and_leaves_no_workspace()
    {
        var g = await GrantedAsync(build: WithConsumerSecretToolAsync);
        using (g.Fixture)
        using (g.Owner)
        {
            using var response = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug));
            var problem = await Problems.AssertAsync(response, HttpStatusCode.Conflict, ErrorCodes.SecretRequired);
            Assert.Equal("CRM_TOKEN", Assert.Single(problem.GetProperty("secrets").EnumerateArray()).GetString());

            await using var scope = api.Services.CreateAsyncScope();
            Assert.False(await scope.ServiceProvider.GetRequiredService<TevrinDbContext>().AppWorkspaces.AnyAsync(w => w.AppId == g.AppId, Ct));
        }
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/stages")]
    [InlineData("GET", "/timeline")]
    [InlineData("GET", "/artifacts")]
    [InlineData("GET", "/artifacts/note/versions/1")]
    [InlineData("GET", "/gates")]
    [InlineData("GET", "/outcomes")]
    [InlineData("POST", "/cancel")]
    [InlineData("POST", "/inputs/note")]
    [InlineData("POST", "/outcomes")]
    [InlineData("POST", "/gates/00000000-0000-0000-0000-000000000001/approve")]
    [InlineData("POST", "/gates/00000000-0000-0000-0000-000000000001/reject")]
    public async Task FR490_FR493_FR494_another_apps_run_is_404_on_every_run_route(string method, string suffix)
    {
        var g = await GrantedAsync();
        var other = await GrantedAsync();
        using (g.Fixture)
        using (g.Owner)
        using (other.Fixture)
        using (other.Owner)
        {
            var run = await StartAsync(g);
            var body = method == "POST" ? suffix switch
            {
                "/inputs/note" => "{\"value\":\"x\"}",
                "/outcomes" => "{\"metric\":\"m\",\"score\":1}",
                _ => "{}",
            } : null;

            using var response = await SendAsync(new HttpMethod(method), $"/v1/runs/{run.Id}{suffix}", other.Token, body);
            await Problems.AssertAsync(response, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }
    }
}
