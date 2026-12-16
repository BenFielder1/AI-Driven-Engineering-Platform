using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Apps;
using Tevrin.ConsumerApi.Runs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Triggers;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.Engine.Runtime.Triggers;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.IntegrationTests.ConsumerApi;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Apps;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Packs;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.Apps;

/// <summary>
/// FR-498, §4.114 (1.0.0, M104): an app's webhooks (<c>/api/apps/{appId}/webhooks…</c>) and their deliveries. The receiver
/// is an in-process stub (<see cref="ScriptedToolTransport"/>, §8 Tests): no request leaves the test, and hosts resolve to a
/// public documentation address (<see cref="StubToolResolver"/>). Deliveries are sent by calling the dispatcher, as the job
/// worker would (it is off in tests).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AppWebhookTests(TevrinApiFactory api)
{
    private const string HookUrl = "https://hooks.acme.test/tevrin";

    private static readonly string[] RunEvents = ["run.started", "run.completed"];

    private static readonly string[] CompletedOnly = ["run.completed"];

    private static readonly string[] UnknownEvent = ["run.exploded"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Hooks(Guid appId) => $"/api/apps/{appId}/webhooks";

    /// <summary>The API with <paramref name="receiver"/> answering every webhook request.</summary>
    private WebApplicationFactory<Program> WithReceiver(ScriptedToolTransport receiver) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IHttpToolTransport>(receiver)));

    private static async Task<AppWebhookWithSecretDto> CreateHookAsync(ApiSession owner, Guid appId, IReadOnlyList<string> events, string url = HookUrl)
    {
        using var response = await owner.Client.PostAsJsonAsync(Hooks(appId), new { url, events }, Ct);
        return await ProjectApi.ReadAsync<AppWebhookWithSecretDto>(response, HttpStatusCode.Created);
    }

    /// <summary>Runs the delivery's job for attempt <paramref name="attempt"/> + 1, as the job worker would.</summary>
    private static async Task<AppWebhookAttemptOutcome> AttemptAsync(WebApplicationFactory<Program> app, Guid deliveryId, int attempt = 0)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppWebhookDispatcher>().DeliverAsync(deliveryId, attempt, Ct);
    }

    private static async Task DeliverAsync(WebApplicationFactory<Program> app, Guid deliveryId) =>
        Assert.Equal(AppWebhookAttemptOutcome.Attempted, await AttemptAsync(app, deliveryId));

    /// <summary>A sweeper pass (with room for other tests' due rows in the shared database).</summary>
    private static async Task QueueDueAsync(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppWebhookDispatcher>().QueueDueAsync(1_000, Ct);
    }

    /// <summary>The queued delivery jobs of <paramref name="deliveryId"/> (this test's own, whatever else is queued).</summary>
    private static async Task<List<AppWebhookDeliveryJob>> JobsForAsync(WebApplicationFactory<Program> app, Guid deliveryId)
    {
        var payloads = await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.Type == PlatformJobTypes.AppWebhookDelivery).Select(j => j.Payload).ToListAsync(Ct));
        return [.. payloads.Select(TevrinJson.Deserialize<AppWebhookDeliveryJob>).Where(j => j.DeliveryId == deliveryId)];
    }

    private static Task<HttpResponseMessage> PingAsync(ApiSession owner, string path) =>
        owner.Client.PostAsync(new Uri($"{path}/test", UriKind.Relative), null, Ct);

    private static Task<List<AppWebhookDelivery>> DeliveriesAsync(WebApplicationFactory<Program> app, Guid webhookId) =>
        ProjectApi.WithDbAsync(app, db => db.AppWebhookDeliveries.AsNoTracking().Where(d => d.WebhookId == webhookId).OrderBy(d => d.Id).ToListAsync(Ct));

    [Fact]
    public async Task FR498_the_owner_creates_lists_changes_rotates_and_deletes_webhooks_up_to_5()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);

        var created = await CreateHookAsync(owner, app.App.Id, ["gate.pending", "run.completed"]);
        Assert.StartsWith(PipelineWebhooks.SecretPrefix, created.Secret, StringComparison.Ordinal);
        Assert.Equal(["run.completed", "gate.pending"], created.Webhook.Events);
        Assert.False(created.Webhook.Paused);

        var listed = await ProjectApi.ReadAsync<List<AppWebhookDto>>(await owner.Client.GetAsync(Hooks(app.App.Id), Ct));
        Assert.Equal(created.Webhook.Id, Assert.Single(listed).Id);
        Assert.DoesNotContain(created.Secret, await (await owner.Client.GetAsync(Hooks(app.App.Id), Ct)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        // §4.107: refused when saved.
        await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync(Hooks(app.App.Id), new { url = "http://hooks.acme.test/x", events = CompletedOnly }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync(Hooks(app.App.Id), new { url = "https://169.254.169.254/latest/meta-data", events = CompletedOnly }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync(Hooks(app.App.Id), new { url = HookUrl, events = UnknownEvent }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        for (var i = 2; i <= 5; i++)
        {
            await CreateHookAsync(owner, app.App.Id, CompletedOnly, $"{HookUrl}/{i}");
        }

        var limit = await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync(Hooks(app.App.Id), new { url = HookUrl, events = CompletedOnly }, Ct), HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal("webhooks", limit.GetProperty("reason").GetString());

        var hook = $"{Hooks(app.App.Id)}/{created.Webhook.Id}";
        var paused = await ProjectApi.ReadAsync<AppWebhookDto>(await owner.Client.PatchAsJsonAsync(hook, new { paused = true }, Ct));
        Assert.True(paused.Paused);
        Assert.Equal(["run.completed", "gate.pending"], paused.Events);
        await Problems.AssertAsync(await owner.Client.PatchAsJsonAsync(hook, new { url = "https://localhost/x" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        var rotated = await ProjectApi.ReadAsync<AppWebhookWithSecretDto>(await owner.Client.PostAsync(new Uri($"{hook}/rotate", UriKind.Relative), null, Ct));
        Assert.NotEqual(created.Secret, rotated.Secret);
        Assert.NotNull(rotated.Webhook.PreviousSecretExpiresAt);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync(hook, Ct)).StatusCode);
        await Problems.AssertAsync(await owner.Client.GetAsync(hook, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Equal(4, (await ProjectApi.ReadAsync<List<AppWebhookDto>>(await owner.Client.GetAsync(Hooks(app.App.Id), Ct))).Count);
    }

    [Fact]
    public async Task FR498_only_the_owner_sees_an_apps_webhooks_and_a_secret_needs_a_browser_session()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        using var other = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        var created = await CreateHookAsync(owner, app.App.Id, CompletedOnly);

        await Problems.AssertAsync(await other.Client.GetAsync(Hooks(app.App.Id), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await other.Client.PostAsJsonAsync(Hooks(app.App.Id), new { url = HookUrl, events = CompletedOnly }, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await other.Client.GetAsync($"{Hooks(app.App.Id)}/{created.Webhook.Id}/deliveries", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        using var pat = ApiSession.BearerClient(api, await PatAsync(owner));
        await Problems.AssertAsync(
            await pat.PostAsJsonAsync(Hooks(app.App.Id), new { url = HookUrl, events = CompletedOnly }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(
            await pat.PostAsync(new Uri($"{Hooks(app.App.Id)}/{created.Webhook.Id}/rotate", UriKind.Relative), null, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        Assert.Equal(HttpStatusCode.OK, (await pat.GetAsync(Hooks(app.App.Id), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR498_a_test_delivery_is_a_signed_ping_and_a_failed_attempt_waits_1_minute()
    {
        var receiver = new ScriptedToolTransport();
        await using var app = WithReceiver(receiver);
        using var owner = await ApiSession.RegisterAsync(app);
        var created = await CreateAppAsync(owner);
        var hook = await CreateHookAsync(owner, created.App.Id, CompletedOnly);
        var path = $"{Hooks(created.App.Id)}/{hook.Webhook.Id}";

        var queued = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(await owner.Client.PostAsync(new Uri($"{path}/test", UriKind.Relative), null, Ct), HttpStatusCode.Accepted);
        Assert.Equal("ping", queued.EventType);
        Assert.Equal(AppWebhookDeliveryStatus.Pending, queued.Status);
        await DeliverAsync(app, queued.Id);

        var (_, uri, headers) = Assert.Single(receiver.Sent);
        Assert.Equal(new Uri(HookUrl), uri);
        Assert.Equal("ping", headers["X-Tevrin-Event"]);
        Assert.Equal(queued.Id.ToString("D"), headers[PipelineWebhookSignature.DeliveryHeader]);
        var body = Assert.Single(receiver.Bodies);
        Assert.True(PipelineWebhookSignature.Verify(headers[PipelineWebhookSignature.SignatureHeader], body, [hook.Secret], DateTimeOffset.UtcNow));
        using (var json = JsonDocument.Parse(body))
        {
            Assert.Equal("ping", json.RootElement.GetProperty("type").GetString());
            Assert.Equal(created.App.ClientId, json.RootElement.GetProperty("app").GetProperty("clientId").GetString());
        }

        var page = await ProjectApi.ReadAsync<AppWebhookDeliveryListDto>(await owner.Client.GetAsync($"{path}/deliveries", Ct));
        var delivered = Assert.Single(page.Items);
        Assert.Equal(AppWebhookDeliveryStatus.Delivered, delivered.Status);
        Assert.Equal(1, delivered.Attempts);
        Assert.Equal(200, delivered.LastStatusCode);

        // §4.114: a non-2xx is retried after 1 minute; the same delivery isn't sent again before then.
        receiver.Status = 500;
        var failing = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(await owner.Client.PostAsync(new Uri($"{path}/test", UriKind.Relative), null, Ct), HttpStatusCode.Accepted);
        var before = DateTimeOffset.UtcNow;
        await DeliverAsync(app, failing.Id);
        Assert.Equal(AppWebhookAttemptOutcome.Skipped, await AttemptAsync(app, failing.Id)); // a duplicate job of attempt 1
        await QueueDueAsync(app);
        Assert.Equal([new AppWebhookDeliveryJob(failing.Id, 0)], await JobsForAsync(app, failing.Id)); // not due again for a minute

        var retry = (await DeliveriesAsync(app, hook.Webhook.Id)).Single(d => d.Id == failing.Id);
        Assert.Equal(AppWebhookDeliveryStatus.Pending, retry.Status);
        Assert.Equal(500, retry.LastStatusCode);
        Assert.InRange(retry.NextAttemptAt!.Value, before.AddSeconds(55), DateTimeOffset.UtcNow.AddSeconds(65));
        Assert.Equal(2, receiver.Sent.Count);
    }

    [Fact]
    public async Task FR498_S4_114_when_a_run_completes_one_run_completed_delivery_arrives_and_verifies()
    {
        var receiver = new ScriptedToolTransport();
        await using var app = WithReceiver(receiver);
        await using var consumer = new TevrinConsumerApiFactory(api.ConnectionString);
        using var client = consumer.CreateClient();
        var (fixture, slug) = await PublishedAsync(app);
        using (fixture)
        {
            using var owner = await ApiSession.RegisterAsync(app);
            var created = await CreateAppAsync(owner);
            await GrantAsync(owner, created.App.Id, slug);
            Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutAsJsonAsync($"/api/apps/{created.App.Id}/llm", new { provider = "fake", model = "fake-model" }, Ct)).StatusCode);
            var hook = await CreateHookAsync(owner, created.App.Id, RunEvents);
            var token = TevrinConsumerApiFactory.Mint(created.App.ClientId, [ScopeRequestRules.PackScope(slug)]);

            // The consumer API starts the run: its save records the run.started delivery (one host writes, api sends).
            using var start = new HttpRequestMessage(HttpMethod.Post, new Uri($"/v1/workflows/{slug}/runs", UriKind.Relative))
            {
                Content = new StringContent(JsonSerializer.Serialize(new { pipeline = $"{slug}.notes", approvalMode = "advisory", subject = "u-17" }), Encoding.UTF8, "application/json"),
            };
            start.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var run = await ProjectApi.ReadAsync<ConsumerRunDto>(await client.SendAsync(start, Ct), HttpStatusCode.Created);
            Assert.Equal("run.started", Assert.Single(await DeliveriesAsync(app, hook.Webhook.Id)).EventType);

            // The run completes (as the driver records it: one tracked save of the run's status).
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
                var stored = await db.PipelineRuns.SingleAsync(r => r.Id == run.Id, Ct);
                stored.Status = GenericRunStatus.Completed;
                stored.CompletedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(Ct);
            }

            var deliveries = await DeliveriesAsync(app, hook.Webhook.Id);
            var completed = Assert.Single(deliveries, d => d.EventType == "run.completed");
            Assert.Equal(run.Id, completed.RunId);
            var payloads = await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
                .Where(j => j.Type == PlatformJobTypes.AppWebhookDelivery).Select(j => j.Payload).ToListAsync(Ct));
            Assert.Single(payloads, p => p.Contains(completed.Id.ToString(), StringComparison.Ordinal));

            await DeliverAsync(app, completed.Id);
            var (_, _, headers) = Assert.Single(receiver.Sent);
            var body = Assert.Single(receiver.Bodies);
            Assert.Equal("run.completed", headers["X-Tevrin-Event"]);
            Assert.True(PipelineWebhookSignature.Verify(headers[PipelineWebhookSignature.SignatureHeader], body, [hook.Secret], DateTimeOffset.UtcNow));
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            Assert.Equal(completed.Id, root.GetProperty("id").GetGuid());
            Assert.Equal("run.completed", root.GetProperty("type").GetString());
            Assert.Equal(created.App.Id, root.GetProperty("app").GetProperty("id").GetGuid());
            Assert.Equal(slug, root.GetProperty("workflow").GetProperty("slug").GetString());
            Assert.Equal("1.0.0", root.GetProperty("workflow").GetProperty("version").GetString());
            Assert.Equal(run.Id, root.GetProperty("run").GetProperty("id").GetGuid());
            Assert.Equal($"{slug}.notes", root.GetProperty("run").GetProperty("pipeline").GetString());
            Assert.Equal("completed", root.GetProperty("run").GetProperty("status").GetString());
            Assert.Equal("u-17", root.GetProperty("run").GetProperty("subject").GetString());
            Assert.False(root.TryGetProperty("gate", out _));
            Assert.Equal(AppWebhookDeliveryStatus.Delivered, (await DeliveriesAsync(app, hook.Webhook.Id)).Single(d => d.Id == completed.Id).Status);
        }
    }

    [Fact]
    public async Task FR498_D64_a_ping_within_a_minute_is_429_an_older_pending_one_is_superseded_and_a_paused_webhook_takes_none()
    {
        var receiver = new ScriptedToolTransport();
        await using var app = WithReceiver(receiver);
        using var owner = await ApiSession.RegisterAsync(app);
        var created = await CreateAppAsync(owner);
        var hook = await CreateHookAsync(owner, created.App.Id, CompletedOnly);
        var path = $"{Hooks(created.App.Id)}/{hook.Webhook.Id}";

        var first = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(await PingAsync(owner, path), HttpStatusCode.Accepted);
        await Problems.AssertAsync(await PingAsync(owner, path), HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        Assert.Single(await DeliveriesAsync(app, hook.Webhook.Id));

        // Once the ping is no longer pending, another may be sent.
        await DeliverAsync(app, first.Id);
        receiver.Status = 500;
        var failing = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(await PingAsync(owner, path), HttpStatusCode.Accepted);
        await DeliverAsync(app, failing.Id);

        // A failed ping waiting to retry (hours, on §4.114's schedule) doesn't block a new test once a minute has passed:
        // the new ping supersedes it, and its retry job finds nothing to do.
        await Problems.AssertAsync(await PingAsync(owner, path), HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        await ProjectApi.WithDbAsync(app, db => db.AppWebhookDeliveries.Where(d => d.Id == failing.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.CreatedAt, DateTimeOffset.UtcNow.AddMinutes(-2)), Ct));
        receiver.Status = 200;
        var fresh = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(await PingAsync(owner, path), HttpStatusCode.Accepted);
        var superseded = (await DeliveriesAsync(app, hook.Webhook.Id)).Single(d => d.Id == failing.Id);
        Assert.Equal(AppWebhookDeliveryStatus.Failed, superseded.Status);
        Assert.Null(superseded.NextAttemptAt);
        Assert.Equal(AppWebhookAttemptOutcome.Skipped, await AttemptAsync(app, failing.Id, attempt: 1));
        await DeliverAsync(app, fresh.Id);
        Assert.Equal(AppWebhookDeliveryStatus.Delivered, (await DeliveriesAsync(app, hook.Webhook.Id)).Single(d => d.Id == fresh.Id).Status);

        var other = await CreateHookAsync(owner, created.App.Id, CompletedOnly, "https://hooks.acme.test/other");
        var otherPath = $"{Hooks(created.App.Id)}/{other.Webhook.Id}";
        await ProjectApi.ReadAsync<AppWebhookDto>(await owner.Client.PatchAsJsonAsync(otherPath, new { paused = true }, Ct));
        await Problems.AssertAsync(await PingAsync(owner, otherPath), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Empty(await DeliveriesAsync(app, other.Webhook.Id));
    }

    [Fact]
    public async Task FR498_D64_the_sweeper_queues_due_retries_as_jobs_without_sending_and_one_attempt_per_webhook_is_in_flight()
    {
        var receiver = new ScriptedToolTransport { Status = 500 };
        await using var app = WithReceiver(receiver);
        using var owner = await ApiSession.RegisterAsync(app);
        var created = await CreateAppAsync(owner);
        var hook = await CreateHookAsync(owner, created.App.Id, CompletedOnly);
        var path = $"{Hooks(created.App.Id)}/{hook.Webhook.Id}";
        var ping = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(await PingAsync(owner, path), HttpStatusCode.Accepted);

        // The first attempt is queued as a job already: the sweeper doesn't queue it again.
        await QueueDueAsync(app);
        Assert.Equal([new AppWebhookDeliveryJob(ping.Id, 0)], await JobsForAsync(app, ping.Id));
        await DeliverAsync(app, ping.Id);
        Assert.Single(receiver.Sent);

        // The retry falls due: the sweeper only queues a job for attempt 2 and sends nothing itself.
        await ProjectApi.WithDbAsync(app, db => db.AppWebhookDeliveries.Where(d => d.Id == ping.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(d => d.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct));
        var queuedAt = DateTimeOffset.UtcNow;
        await QueueDueAsync(app);
        Assert.Single(receiver.Sent);
        await QueueDueAsync(app);
        var leased = (await DeliveriesAsync(app, hook.Webhook.Id)).Single();
        Assert.True(leased.NextAttemptAt > queuedAt.AddMinutes(9));
        Assert.Equal([new AppWebhookDeliveryJob(ping.Id, 0), new AppWebhookDeliveryJob(ping.Id, 1)], (await JobsForAsync(app, ping.Id)).OrderBy(j => j.Attempt));

        // While another attempt of the same webhook is in flight (its lock held), the job is told to come back later.
        var (kind, key) = AppWebhookDispatcher.LockKey(hook.Webhook.Id);
        await using (var holder = new Npgsql.NpgsqlConnection(api.ConnectionString))
        {
            await holder.OpenAsync(Ct);
            await using (var take = new Npgsql.NpgsqlCommand("SELECT pg_advisory_lock(@kind, @key)", holder))
            {
                take.Parameters.AddWithValue("kind", kind);
                take.Parameters.AddWithValue("key", key);
                await take.ExecuteNonQueryAsync(Ct);
            }

            await ProjectApi.WithDbAsync(app, db => db.AppWebhookDeliveries.Where(d => d.Id == ping.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(d => d.NextAttemptAt, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct));
            Assert.Equal(AppWebhookAttemptOutcome.Busy, await AttemptAsync(app, ping.Id, attempt: 1));
            Assert.Single(receiver.Sent);

            // A busy job extends the queue lease, so the sweeper adds no duplicate while it waits.
            await QueueDueAsync(app);
            Assert.Equal(2, (await JobsForAsync(app, ping.Id)).Count);

            // Release the lock explicitly: a pooled connection is only reset when it's next used, so disposing it can
            // leave the session lock held and make the next attempt Busy as well.
            await using var release = new Npgsql.NpgsqlCommand("SELECT pg_advisory_unlock(@kind, @key)", holder);
            release.Parameters.AddWithValue("kind", kind);
            release.Parameters.AddWithValue("key", key);
            await release.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal(AppWebhookAttemptOutcome.Attempted, await AttemptAsync(app, ping.Id, attempt: 1));
        Assert.Equal(2, receiver.Sent.Count);
        Assert.Equal(AppWebhookAttemptOutcome.Skipped, await AttemptAsync(app, ping.Id, attempt: 1));
    }
}
