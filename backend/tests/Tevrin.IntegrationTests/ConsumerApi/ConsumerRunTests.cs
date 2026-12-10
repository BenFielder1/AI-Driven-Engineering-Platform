using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.ConsumerApi.Runs;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.ConsumerApi;

/// <summary>
/// FR-492–FR-494, FR-497, FR-500 (1.0.0, M103 part b), §4.112, §4.113: an app starts, reads and acts on runs through the
/// consumer API, on the shared database. The API's job worker is off in tests, so started runs stay active at their first
/// stage; gates are added to the database where a test needs one.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ConsumerRunTests(TevrinApiFactory api) : IAsyncLifetime
{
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

    private sealed record Granted(string Slug, ApiSession Owner, Guid AppId, string ClientId, string Token);

    /// <summary>A published user pack, an app of a new user with access to it and (unless <paramref name="bind"/> is false)
    /// the keyless fake LLM bound, and a token with the pack's scope.</summary>
    private async Task<Granted> GrantedAsync(bool bind = true)
    {
        var (_, slug) = await PublishedAsync(api);
        var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        if (bind)
        {
            using var put = await owner.Client.PutAsJsonAsync($"/api/apps/{app.App.Id}/llm", new { provider = "fake", model = "fake-model" }, Ct);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        return new Granted(slug, owner, app.App.Id, app.App.ClientId, TevrinConsumerApiFactory.Mint(app.App.ClientId, [ScopeRequestRules.PackScope(slug)]));
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string token, string? body = null, string? idempotencyKey = null, HttpClient? client = null)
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

        return (client ?? _client).SendAsync(request, Ct);
    }

    private static string StartBody(string slug, string? subject = null) =>
        JsonSerializer.Serialize(new { pipeline = $"{slug}.notes", approvalMode = "advisory", subject });

    private async Task<ConsumerRunDto> StartAsync(Granted g, string? subject = null)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug, subject));
        return await ProjectApi.ReadAsync<ConsumerRunDto>(response, HttpStatusCode.Created);
    }

    [Fact]
    public async Task FR492_a_start_is_201_with_a_location_and_pins_the_latest_version_in_the_subjects_workspace()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            using var response = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug, "u-17"));
            var run = await ProjectApi.ReadAsync<ConsumerRunDto>(response, HttpStatusCode.Created);

            Assert.Equal($"/v1/runs/{run.Id}", response.Headers.Location?.ToString());
            Assert.Equal((g.Slug, $"{g.Slug}.notes", "1.0.0", "u-17"), (run.Workflow, run.Pipeline, run.Version, run.Subject));

            await using var scope = api.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            var workspace = await db.AppWorkspaces.AsNoTracking().SingleAsync(w => w.AppId == g.AppId, Ct);
            var project = await db.Projects.AsNoTracking().SingleAsync(p => p.Id == workspace.ProjectId, Ct);
            Assert.Equal((ProjectKind.App, "u-17"), (project.Kind, workspace.Subject));
            Assert.EndsWith($" / {g.Slug} / u-17", project.Name, StringComparison.Ordinal);
            Assert.True(await db.ProjectMembers.AnyAsync(m => m.ProjectId == project.Id && m.UserId == g.Owner.User!.Id && m.Role == Tevrin.Domain.Access.ProjectRole.Owner, Ct));
            Assert.True(await db.Events.AnyAsync(e => e.ProjectId == project.Id && e.Type == EventTypes.AppRunStarted && e.Actor == $"app:{g.ClientId}", Ct));
        }
    }

    [Fact]
    public async Task FR492_FR493_S4_112_worked_example_two_subjects_two_workspaces_and_the_subject_filter()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            await StartAsync(g, "u-17");
            await StartAsync(g, "u-17");
            await StartAsync(g, "u-18");

            var u17 = await ProjectApi.ReadAsync<ConsumerRunListDto>(await SendAsync(HttpMethod.Get, $"/v1/workflows/{g.Slug}/runs?subject=u-17", g.Token));
            Assert.Equal(2, u17.Items.Count);
            Assert.All(u17.Items, r => Assert.Equal("u-17", r.Subject));

            var workspaces = await ProjectApi.ReadAsync<List<JsonElement>>(await g.Owner.Client.GetAsync($"/api/apps/{g.AppId}/workspaces", Ct));
            Assert.Equal(2, workspaces.Count);
        }
    }

    [Fact]
    public async Task FR492_S4_113_worked_example_replay_and_conflict()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            var body = StartBody(g.Slug);
            using var first = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, body, "k1");
            var r1 = await ProjectApi.ReadAsync<ConsumerRunDto>(first, HttpStatusCode.Created);

            using var replay = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, body, "k1");
            Assert.Equal(r1.Id, (await ProjectApi.ReadAsync<ConsumerRunDto>(replay, HttpStatusCode.OK)).Id);
            Assert.Equal("true", replay.Headers.GetValues(RunEndpoints.IdempotencyReplayedHeader).Single());

            using var changed = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug, "other"), "k1");
            await Problems.AssertAsync(changed, HttpStatusCode.Conflict, ErrorCodes.IdempotencyConflict);

            using var badKey = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, body, "has space");
            await Problems.AssertAsync(badKey, HttpStatusCode.BadRequest, ErrorCodes.Validation);
        }
    }

    [Fact]
    public async Task FR492_S4_113_a_start_past_the_active_run_quota_is_429_naming_active_runs()
    {
        await using var limited = new TevrinConsumerApiFactory(api.ConnectionString, activeRunsPerApp: 1);
        using var client = limited.CreateClient();
        var g = await GrantedAsync();
        using (g.Owner)
        {
            using var first = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug), client: client);
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);

            using var second = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug), client: client);
            var problem = await Problems.AssertAsync(second, HttpStatusCode.TooManyRequests, ErrorCodes.QuotaExceeded);
            Assert.Equal("activeRuns", problem.GetProperty("reason").GetString());
            Assert.NotNull(second.Headers.RetryAfter);
        }
    }

    [Fact]
    public async Task FR497_S4_115_without_an_llm_binding_the_start_is_409_and_no_workspace_exists()
    {
        var g = await GrantedAsync(bind: false);
        using (g.Owner)
        {
            using var response = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug));
            await Problems.AssertAsync(response, HttpStatusCode.Conflict, ErrorCodes.ProviderNotConfigured);

            await using var scope = api.Services.CreateAsyncScope();
            Assert.False(await scope.ServiceProvider.GetRequiredService<TevrinDbContext>().AppWorkspaces.AnyAsync(w => w.AppId == g.AppId, Ct));
        }
    }

    [Fact]
    public async Task FR497_binding_someone_elses_connection_is_403_CREDENTIAL_NOT_OWNER()
    {
        var g = await GrantedAsync(bind: false);
        using var other = await ApiSession.RegisterAsync(api);
        using (g.Owner)
        {
            var connection = await AddConnectionAsync(other.User!.Id);
            using var put = await g.Owner.Client.PutAsJsonAsync(
                $"/api/apps/{g.AppId}/llm", new { provider = "anthropic", model = "claude-sonnet", credentialId = connection }, Ct);
            await Problems.AssertAsync(put, HttpStatusCode.Forbidden, ErrorCodes.CredentialNotOwner);
        }
    }

    [Fact]
    public async Task FR492_bad_inputs_unknown_pipelines_and_versions_are_refused_before_any_run()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            using var unknownPipeline = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, JsonSerializer.Serialize(new { pipeline = "notes" }));
            await Problems.AssertAsync(unknownPipeline, HttpStatusCode.BadRequest, ErrorCodes.Validation);

            using var undeclared = await SendAsync(
                HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, JsonSerializer.Serialize(new { pipeline = $"{g.Slug}.notes", inputs = new { nope = 1 } }));
            await Problems.AssertAsync(undeclared, HttpStatusCode.BadRequest, ErrorCodes.Validation);

            using var version = await SendAsync(
                HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, JsonSerializer.Serialize(new { pipeline = $"{g.Slug}.notes", version = "9.9.9" }));
            await Problems.AssertAsync(version, HttpStatusCode.Conflict, ErrorCodes.PackVersionUnavailable);

            using var badSubject = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, StartBody(g.Slug, "has space"));
            await Problems.AssertAsync(badSubject, HttpStatusCode.BadRequest, ErrorCodes.Validation);

            using var notJson = await SendAsync(HttpMethod.Post, $"/v1/workflows/{g.Slug}/runs", g.Token, "nope");
            await Problems.AssertAsync(notJson, HttpStatusCode.BadRequest, ErrorCodes.Validation);
        }
    }

    [Fact]
    public async Task FR493_FR490_a_run_reads_its_stages_timeline_artifacts_and_gates_and_another_apps_run_is_404()
    {
        var g = await GrantedAsync();
        var other = await GrantedAsync();
        using (g.Owner)
        using (other.Owner)
        {
            var run = await StartAsync(g);

            Assert.Equal(run.Id, (await ProjectApi.ReadAsync<ConsumerRunDto>(await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}", g.Token))).Id);
            Assert.NotEmpty(await ProjectApi.ReadAsync<List<JsonElement>>(await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}/stages", g.Token)));
            var timeline = await (await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}/timeline", g.Token)).Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain("Write a short note", timeline, StringComparison.Ordinal);
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}/artifacts", g.Token)).StatusCode);
            Assert.Empty(await ProjectApi.ReadAsync<List<JsonElement>>(await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}/gates", g.Token)));
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}/outcomes", g.Token)).StatusCode);

            using var foreign = await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}", other.Token);
            await Problems.AssertAsync(foreign, HttpStatusCode.NotFound, ErrorCodes.NotFound);
            using var missing = await SendAsync(HttpMethod.Get, $"/v1/runs/{Guid.CreateVersion7()}", g.Token);
            await Problems.AssertAsync(missing, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }
    }

    [Fact]
    public async Task FR494_an_app_approves_a_pending_gate_as_app_client_id_with_its_label()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            var run = await StartAsync(g);
            var gateId = await AddPendingGateAsync(run.Id);

            using var tooLong = await SendAsync(HttpMethod.Post, $"/v1/runs/{run.Id}/gates/{gateId}/approve", g.Token, JsonSerializer.Serialize(new { decidedBy = new string('a', 201) }));
            await Problems.AssertAsync(tooLong, HttpStatusCode.BadRequest, ErrorCodes.Validation);

            using var approve = await SendAsync(
                HttpMethod.Post, $"/v1/runs/{run.Id}/gates/{gateId}/approve", g.Token, JsonSerializer.Serialize(new { comment = "Looks right", decidedBy = "sam@acme.test" }));
            var gate = await ProjectApi.ReadAsync<ConsumerGateDto>(approve);
            Assert.Equal((GateStatus.Approved, $"app:{g.ClientId}", "sam@acme.test"), (gate.Status, gate.DecidedBy, gate.DecidedByLabel));

            using var again = await SendAsync(HttpMethod.Post, $"/v1/runs/{run.Id}/gates/{gateId}/approve", g.Token, "{}");
            await Problems.AssertAsync(again, HttpStatusCode.Conflict, ErrorCodes.GateNotPending);

            await using var scope = api.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            Assert.True(await db.Events.AnyAsync(e => e.Type == EventTypes.GateApproved && e.Actor == $"app:{g.ClientId}", Ct));
        }
    }

    [Fact]
    public async Task FR494_an_app_cancels_its_run_and_a_finished_run_is_409()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            var run = await StartAsync(g);

            var cancelled = await ProjectApi.ReadAsync<ConsumerRunDto>(await SendAsync(HttpMethod.Post, $"/v1/runs/{run.Id}/cancel", g.Token));
            Assert.Equal(GenericRunStatus.Cancelled, cancelled.Status);

            using var again = await SendAsync(HttpMethod.Post, $"/v1/runs/{run.Id}/cancel", g.Token);
            await Problems.AssertAsync(again, HttpStatusCode.Conflict, ErrorCodes.RunNotActive);
        }
    }

    [Fact]
    public async Task FR500_the_owner_lists_the_apps_runs_and_deletes_a_workspace_with_its_runs()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            var run = await StartAsync(g, "u-1");

            var runs = await ProjectApi.ReadAsync<JsonElement>(await g.Owner.Client.GetAsync($"/api/apps/{g.AppId}/runs?workflow={g.Slug}&subject=u-1", Ct));
            Assert.Equal(run.Id, runs.GetProperty("items")[0].GetProperty("id").GetGuid());

            var workspaces = await ProjectApi.ReadAsync<List<JsonElement>>(await g.Owner.Client.GetAsync($"/api/apps/{g.AppId}/workspaces", Ct));
            var workspaceId = Assert.Single(workspaces).GetProperty("id").GetGuid();
            using var deleted = await g.Owner.Client.DeleteAsync($"/api/apps/{g.AppId}/workspaces/{workspaceId}", Ct);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

            using var gone = await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}", g.Token);
            await Problems.AssertAsync(gone, HttpStatusCode.NotFound, ErrorCodes.NotFound);

            using var outsider = await ApiSession.RegisterAsync(api);
            using var notYours = await outsider.Client.GetAsync($"/api/apps/{g.AppId}/runs", Ct);
            await Problems.AssertAsync(notYours, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }
    }

    [Fact]
    public async Task FR488_the_publisher_sees_the_apps_runs_of_the_last_30_days_per_version()
    {
        var (fixture, slug) = await PublishedAsync(api);
        using var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        using var put = await owner.Client.PutAsJsonAsync($"/api/apps/{app.App.Id}/llm", new { provider = "fake", model = "fake-model" }, Ct);
        var token = TevrinConsumerApiFactory.Mint(app.App.ClientId, [ScopeRequestRules.PackScope(slug)]);
        using var started = await SendAsync(HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, StartBody(slug));
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);

        var view = Assert.Single(await PublisherViewAsync(fixture));
        Assert.Equal(1, Assert.Single(view.RunsLast30Days, r => r.Version == "1.0.0").Runs);
    }

    [Fact]
    public async Task FR489_FR502_starting_and_acting_on_runs_never_resolves_data_protection()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            var run = await StartAsync(g);
            await SendAsync(HttpMethod.Get, $"/v1/runs/{run.Id}/timeline", g.Token);
            await SendAsync(HttpMethod.Post, $"/v1/runs/{run.Id}/cancel", g.Token);

            Assert.Equal(0, _consumer.DataProtection.Requests);
        }
    }

    [Fact]
    public async Task FR499_a_consumer_api_commit_notifies_tevrin_live_with_ids_only()
    {
        var g = await GrantedAsync();
        using (g.Owner)
        {
            await using var connection = new Npgsql.NpgsqlConnection(api.ConnectionString);
            await connection.OpenAsync(Ct);
            var received = new System.Collections.Concurrent.ConcurrentQueue<string>();
            connection.Notification += (_, e) => received.Enqueue(e.Payload);
            await using (var listen = new Npgsql.NpgsqlCommand($"LISTEN {Tevrin.Platform.Domain.Live.LiveRelayMessages.Channel}", connection))
            {
                await listen.ExecuteNonQueryAsync(Ct);
            }

            var run = await StartAsync(g);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (received.IsEmpty && DateTimeOffset.UtcNow < deadline)
            {
                await connection.WaitAsync(TimeSpan.FromMilliseconds(250), Ct);
            }

            await using var scope = api.Services.CreateAsyncScope();
            var projectId = (await scope.ServiceProvider.GetRequiredService<TevrinDbContext>().PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == run.Id, Ct)).ProjectId;
            var messages = received.Select(Tevrin.Platform.Domain.Live.LiveRelayMessages.Parse).OfType<Tevrin.Platform.Domain.Live.LiveRelayMessage>().ToList();
            Assert.Contains(messages, m => m.ProjectId == projectId);
            Assert.All(received, p => Assert.True(Encoding.UTF8.GetByteCount(p) < 1024));
        }
    }

    /// <summary>An Anthropic connection of <paramref name="userId"/>, added directly (its key is never read here).</summary>
    private async Task<Guid> AddConnectionAsync(Guid userId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var credential = new Tevrin.Domain.Entities.LlmCredential
        {
            UserId = userId,
            Provider = Tevrin.Engine.Domain.Entities.LlmProvider.Anthropic,
            Label = "Other's",
            SecretEncrypted = "not-a-real-key",
        };
        db.LlmCredentials.Add(credential);
        await db.SaveChangesAsync(Ct);
        return credential.Id;
    }

    /// <summary>A pending gate on the run's current stage, as the driver would add at a gated stage.</summary>
    private async Task<Guid> AddPendingGateAsync(Guid runId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var run = await db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct);
        var gate = new Tevrin.Engine.Domain.Entities.ApprovalGate
        {
            ProjectId = run.ProjectId,
            PipelineRunId = run.Id,
            Type = "publish_approval",
            Status = GateStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ApprovalGates.Add(gate);
        await db.SaveChangesAsync(Ct);
        return gate.Id;
    }
}
