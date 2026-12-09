using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Tevrin.Api.Features.Apps;
using Tevrin.Api.Features.Packs;
using Tevrin.Engine.Runtime.Tools;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.AuthServer;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Apps;
using Tevrin.Platform.Domain.Access;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.ConsumerApi;

/// <summary>
/// FR-503 (1.0.0, M105): <c>docs/guides/integrate-a-workflow.md</c> run end to end against the real hosts in-process
/// (api, auth, consumer API) on the shared database, in the guide's order. Paths, headers, field names and error codes are
/// the guide's literal strings, so a rename in the product or the guide breaks this test. The job worker is off in tests:
/// the run stays at its first stage, a pending gate is added as the driver would, and webhook deliveries are sent by
/// calling the dispatcher with an in-process receiver (<see cref="ScriptedToolTransport"/>). The signature is checked with
/// <see cref="GuideVerify"/>, the guide's algorithm written from its text, never with the product's signer.
/// Not run here (covered elsewhere or not reachable without a real LLM): SECRET_REQUIRED, RATE_LIMITED, QUOTA_EXCEEDED,
/// INVALID_DECISION, VARIANT_CHOICE_INVALID, OUTCOME_TARGET_MISSING, DEFINITION_UNAVAILABLE.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class IntegrationGuideFlowTests(TevrinApiFactory api)
{
    private const string HookUrl = "https://hooks.acme.test/tevrin";
    private const string Subject = "tenant-17";
    private const string TicketText = "The export button is broken";

    private const string TriageYaml = """
        pipeline: triage
        version: 1
        title: Triage
        triggers: [{ kind: manual }]
        approval_modes: [advisory]
        default_approval_mode: advisory
        concurrency: { runs: one }
        start: [draft]
        artifacts:
          ticket: { title: Ticket, format: json, schema: ticket.schema.json, approval: auto_lock, cascade: none, input: true }
          note: { title: Note, format: markdown, approval: auto_lock, cascade: downstream }
        statuses:
          draft: { generic: active }
          done: { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: draft
            agent: { key: writer, prompt: writer }
            inputs: [ticket]
            output: note
          - id: done
            title: Done
            status: done

        """;

    private static readonly string[] RequiredText = ["text"];
    private static readonly string[] GuideEvents = ["gate.pending", "run.completed"];
    private static readonly string[] PendingOnly = ["gate.pending"];
    private static readonly string[] PipelineLists = ["triggers", "approvalModes", "gates", "outputs"];
    private static readonly string[] RunReads = ["stages", "timeline", "gates", "outcomes"];
    private static readonly string[] PingFields = ["app", "createdAt", "id", "type"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The guide's "Verify the signature" steps, implemented from its text: <c>t</c> and every <c>v1</c> from the
    /// header, a 300-second tolerance, HMAC-SHA256 keyed with the UTF-8 secret over <c>&lt;t&gt;.&lt;raw body&gt;</c>, lowercase hex,
    /// compared in constant time; any match accepts.</summary>
    private static bool GuideVerify(string? header, byte[] rawBody, IReadOnlyList<string> secrets, long nowSeconds)
    {
        if (string.IsNullOrEmpty(header) || header.Length > 1024 || secrets.Count == 0)
        {
            return false;
        }

        long? timestamp = null;
        var signatures = new List<byte[]>();
        foreach (var part in header.Split(','))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                return false;
            }

            var key = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            if (key == "t")
            {
                if (timestamp is not null || value.Length == 0 || !value.All(char.IsAsciiDigit))
                {
                    return false;
                }

                timestamp = long.Parse(value, CultureInfo.InvariantCulture);
            }
            else if (key == "v1")
            {
                if (value.Length != 64 || !value.All(char.IsAsciiHexDigit))
                {
                    return false;
                }

                signatures.Add(Convert.FromHexString(value));
            }
        }

        if (timestamp is not { } t || signatures.Count == 0 || Math.Abs(nowSeconds - t) > 300)
        {
            return false;
        }

        var matched = false;
        var message = Encoding.ASCII.GetBytes($"{t}.").Concat(rawBody).ToArray();
        foreach (var secret in secrets)
        {
            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), message);
            foreach (var signature in signatures)
            {
                matched = CryptographicOperations.FixedTimeEquals(expected, signature) || matched;
            }
        }

        return matched;
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    [Fact]
    public void FR503_the_guides_test_vector_is_accepted_at_100_seconds_and_refused_at_301()
    {
        const string Header = "t=1700000000,v1=8ad37ba156048ae0e0a5533c75cdf26fee88b07f93cb57ee4c80adb053012032";
        var body = Encoding.UTF8.GetBytes("""{"a":1}""");

        Assert.Equal(7, body.Length);
        Assert.True(GuideVerify(Header, body, ["whsec"], 1700000100));
        Assert.False(GuideVerify(Header, body, ["whsec"], 1700000301));
        Assert.False(GuideVerify(Header, body, ["other"], 1700000100));
        Assert.False(GuideVerify(Header, Encoding.UTF8.GetBytes("""{"a":2}"""), ["whsec"], 1700000100));
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? token, string? json = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return request;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body, HttpResponseMessage Response)> SendAsync(
        HttpClient client, HttpMethod method, string path, string? token, string? json = null, string? idempotencyKey = null)
    {
        using var request = Request(method, path, token, json, idempotencyKey);
        var response = await client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        var body = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
        return (response.StatusCode, body, response);
    }

    private static async Task ExpectProblemAsync(HttpClient client, HttpMethod method, string path, string? token, HttpStatusCode status, string errorCode, string? json = null)
    {
        using var request = Request(method, path, token, json);
        using var response = await client.SendAsync(request, Ct);
        await Problems.AssertAsync(response, status, errorCode);
    }

    /// <summary>The guide's token request (HTTP Basic, form body) to the auth host's <c>/connect/token</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonElement Body)> TokenAsync(HttpClient auth, string clientId, string secret, string? scope)
    {
        var form = new Dictionary<string, string> { ["grant_type"] = "client_credentials" };
        if (scope is not null)
        {
            form["scope"] = scope;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/connect/token", UriKind.Relative)) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{secret}")));
        using var response = await auth.SendAsync(request, Ct);
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement.Clone());
    }

    /// <summary>The notes pack plus the guide's made-up <c>ticket</c> JSON input and a <c>triage</c> pipeline using it.</summary>
    private static async Task AddTriageAsync(ProjectFixture fixture)
    {
        var client = fixture.Contributor.Client;
        await ProjectApi.ReadAsync<PackArtifactTemplateDto>(
            await client.PostAsJsonAsync(
                $"{UserPackApi.PackPath(fixture)}/artifacts",
                new
                {
                    key = "ticket",
                    title = "Ticket",
                    format = "json",
                    schema = new { type = "object", required = RequiredText, properties = new { text = new { type = "string" } } },
                    approval = "auto_lock",
                    cascade = "none",
                    input = true,
                    scope = "run",
                },
                Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<UserPackPipelineDto>(
            await client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/pipelines", new { key = "triage", title = "Triage", mode = "yaml", yaml = TriageYaml }, Ct),
            HttpStatusCode.Created);
    }

    /// <summary>The consumer API trusting the auth host's published keys (discovery, then <c>jwks_uri</c>).</summary>
    private static async Task<TevrinConsumerApiFactory> ConsumerTrustingAsync(string connectionString, HttpClient auth)
    {
        using var discovery = JsonDocument.Parse(await auth.GetStringAsync(new Uri("/.well-known/openid-configuration", UriKind.Relative), Ct));
        var jwks = new Uri(discovery.RootElement.GetProperty("jwks_uri").GetString()!).PathAndQuery;
        var keys = new JsonWebKeySet(await auth.GetStringAsync(new Uri(jwks, UriKind.Relative), Ct)).GetSigningKeys();
        return new TevrinConsumerApiFactory(connectionString, keys);
    }

    /// <summary>A pending gate at the run's current stage, as the driver adds it (its save records <c>gate.pending</c>).</summary>
    private static async Task<Guid> AddPendingGateAsync(WebApplicationFactory<Program> app, Guid runId)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var run = await db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct);
        var gate = new ApprovalGate
        {
            ProjectId = run.ProjectId,
            PipelineRunId = run.Id,
            Type = "triage_approval",
            Status = GateStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.ApprovalGates.Add(gate);
        await db.SaveChangesAsync(Ct);
        return gate.Id;
    }

    private static async Task DeliverAsync(WebApplicationFactory<Program> app, Guid deliveryId)
    {
        await using var scope = app.Services.CreateAsyncScope();
        Assert.Equal(AppWebhookAttemptOutcome.Attempted, await scope.ServiceProvider.GetRequiredService<AppWebhookDispatcher>().DeliverAsync(deliveryId, 0, Ct));
    }

    /// <summary>The request the receiver got for <paramref name="deliveryId"/>, by its <c>X-Tevrin-Delivery</c> header.</summary>
    private static (Dictionary<string, string> Headers, byte[] Body) Received(ScriptedToolTransport receiver, Guid deliveryId)
    {
        var sent = receiver.Sent;
        var bodies = receiver.Bodies;
        var index = Enumerable.Range(0, sent.Count).Single(i => sent[i].Headers.GetValueOrDefault("X-Tevrin-Delivery") == deliveryId.ToString("D"));
        Assert.Equal(new Uri(HookUrl), sent[index].Uri);
        Assert.Equal("POST", sent[index].Method);
        return (sent[index].Headers, bodies[index]);
    }

    [Fact]
    public async Task FR503_the_integration_guide_runs_end_to_end_in_its_order()
    {
        var receiver = new ScriptedToolTransport();
        await using var web = api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IHttpToolTransport>(receiver)));
        await using var authHost = new TevrinAuthFactory(api.ConnectionString);
        using var auth = authHost.CreateClient();
        var (fixture, slug) = await PublishedAsync(web, build: AddTriageAsync);
        using var publisher = fixture;
        using var owner = await ApiSession.RegisterAsync(web);
        var scope = $"pack:{slug}";
        var pipeline = $"{slug}.triage";

        // Register an app — in the UI: the client secret is shown once, and the app's page never shows it again.
        var uiApp = await CreateAppAsync(owner, "Guide UI app");
        Assert.StartsWith("tevrin_cs_", uiApp.ClientSecret, StringComparison.Ordinal);
        var page = await owner.Client.GetStringAsync(new Uri($"/api/apps/{uiApp.App.Id}", UriKind.Relative), Ct);
        Assert.Contains(uiApp.App.ClientId, page, StringComparison.Ordinal);
        Assert.DoesNotContain(uiApp.ClientSecret, page, StringComparison.Ordinal);

        // Register an app — with the API: an initial access token, then POST /connect/register (spent by one registration).
        var iat = await ProjectApi.ReadAsync<CreatedInitialAccessTokenDto>(
            await owner.Client.PostAsync(new Uri("/api/apps/initial-access-tokens", UriKind.Relative), null, Ct), HttpStatusCode.Created);
        const string Registration = """{"client_name":"Acme triage bot","grant_types":["client_credentials"]}""";
        var (registered, client, _) = await SendAsync(auth, HttpMethod.Post, "/connect/register", iat.Token, Registration);
        Assert.Equal(HttpStatusCode.Created, registered);
        var clientId = client.GetProperty("client_id").GetString()!;
        var clientSecret = client.GetProperty("client_secret").GetString()!;
        Assert.StartsWith("app_", clientId, StringComparison.Ordinal);
        Assert.StartsWith("tevrin_cs_", clientSecret, StringComparison.Ordinal);
        var used = await SendAsync(auth, HttpMethod.Post, "/connect/register", iat.Token, Registration);
        Assert.Equal((HttpStatusCode.Unauthorized, "invalid_token"), (used.Status, used.Body.GetProperty("error").GetString()));
        var iat2 = await ProjectApi.ReadAsync<CreatedInitialAccessTokenDto>(
            await owner.Client.PostAsync(new Uri("/api/apps/initial-access-tokens", UriKind.Relative), null, Ct), HttpStatusCode.Created);
        var badProfile = await SendAsync(
            auth, HttpMethod.Post, "/connect/register", iat2.Token, """{"client_name":"x","grant_types":["client_credentials"],"redirect_uris":["https://x.example/cb"]}""");
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_client_metadata"), (badProfile.Status, badProfile.Body.GetProperty("error").GetString()));
        var apps = await ProjectApi.ReadAsync<List<DeveloperAppDto>>(await owner.Client.GetAsync(new Uri("/api/apps", UriKind.Relative), Ct));
        var appId = apps.Single(a => a.ClientId == clientId).Id;

        // Get access: POST /api/apps/{appId}/access with { "packSlug": … }; repeating it returns 200.
        using (var granted = await owner.Client.PostAsJsonAsync($"/api/apps/{appId}/access", new { packSlug = slug }, Ct))
        {
            Assert.True(granted.IsSuccessStatusCode, $"access request: {(int)granted.StatusCode}");
        }

        using (var again = await owner.Client.PostAsJsonAsync($"/api/apps/{appId}/access", new { packSlug = slug }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        // Get a token: client credentials with scope pack:<slug>.
        var (tokenStatus, tokenBody) = await TokenAsync(auth, clientId, clientSecret, scope);
        Assert.Equal(HttpStatusCode.OK, tokenStatus);
        Assert.Equal("Bearer", tokenBody.GetProperty("token_type").GetString());
        Assert.InRange(tokenBody.GetProperty("expires_in").GetInt32(), 1799, 1800); // rounded down when written
        Assert.Equal(scope, tokenBody.GetProperty("scope").GetString());
        var token = tokenBody.GetProperty("access_token").GetString()!;
        var (badScope, badScopeBody) = await TokenAsync(auth, clientId, clientSecret, "pack:nope");
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_scope"), (badScope, badScopeBody.GetProperty("error").GetString()));
        var (noScopeStatus, noScopeBody) = await TokenAsync(auth, clientId, clientSecret, null);
        Assert.Equal(HttpStatusCode.OK, noScopeStatus);
        var unscoped = noScopeBody.GetProperty("access_token").GetString()!;

        await using var consumerHost = await ConsumerTrustingAsync(api.ConnectionString, auth);
        using var consumer = consumerHost.CreateClient();

        // Discover workflows: listing needs a valid token only, not a scope.
        var list = await SendAsync(consumer, HttpMethod.Get, "/v1/workflows", unscoped);
        Assert.Equal(HttpStatusCode.OK, list.Status);
        var item = list.Body.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("slug").GetString() == slug);
        Assert.Equal((scope, "1.0.0"), (item.GetProperty("scope").GetString(), item.GetProperty("latestVersion").GetString()));
        Assert.False(string.IsNullOrEmpty(item.GetProperty("title").GetString()));
        var described = await SendAsync(consumer, HttpMethod.Get, $"/v1/workflows/{slug}", token);
        Assert.Equal(HttpStatusCode.OK, described.Status);
        var triage = described.Body.GetProperty("pipelines").EnumerateArray().Single(p => p.GetProperty("id").GetString() == pipeline);
        foreach (var field in PipelineLists)
        {
            Assert.Equal(JsonValueKind.Array, triage.GetProperty(field).ValueKind);
        }

        var ticketInput = triage.GetProperty("inputs").EnumerateArray().Single(i => i.GetProperty("key").GetString() == "ticket");
        Assert.Equal(JsonValueKind.Object, ticketInput.GetProperty("schema").ValueKind);
        Assert.Equal(JsonValueKind.Array, described.Body.GetProperty("secrets").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(consumer, HttpMethod.Get, $"/v1/workflows/{slug}?version=1.0.0", token)).Status);

        // Webhooks: the owner registers one in a browser session; a personal access token gets 403.
        using (var pat = ApiSession.BearerClient(web, await PatAsync(owner)))
        {
            using var refused = await pat.PostAsJsonAsync($"/api/apps/{appId}/webhooks", new { url = HookUrl, events = PendingOnly }, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var hook = await ProjectApi.ReadAsync<AppWebhookWithSecretDto>(
            await owner.Client.PostAsJsonAsync($"/api/apps/{appId}/webhooks", new { url = HookUrl, events = GuideEvents }, Ct),
            HttpStatusCode.Created);
        var hookPath = $"/api/apps/{appId}/webhooks/{hook.Webhook.Id}";

        // Start a run — refused first with no LLM binding, then the binding is set on the app's Settings.
        var startBody = "{\"pipeline\":\"" + pipeline + "\",\"subject\":\"" + Subject + "\",\"inputs\":{\"ticket\":{\"text\":\"" + TicketText + "\"}}}";
        await ExpectProblemAsync(consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, HttpStatusCode.Conflict, "PROVIDER_NOT_CONFIGURED", startBody);
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutAsJsonAsync($"/api/apps/{appId}/llm", new { provider = "fake", model = "fake-model" }, Ct)).StatusCode);

        var started = await SendAsync(consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, startBody, "ticket-4711");
        Assert.Equal(HttpStatusCode.Created, started.Status);
        var run = started.Body;
        var runId = run.GetProperty("id").GetGuid();
        Assert.Equal($"/v1/runs/{runId}", started.Response.Headers.Location?.ToString());
        // §4.57: the derived status; the job worker is off in tests, so the run's first stage.run job stays queued: running.
        Assert.Equal(
            (slug, pipeline, "1.0.0", Subject, "running", "advisory"),
            (run.GetProperty("workflow").GetString(), run.GetProperty("pipeline").GetString(), run.GetProperty("version").GetString(),
             run.GetProperty("subject").GetString(), run.GetProperty("status").GetString(), run.GetProperty("approvalMode").GetString()));
        Assert.False(string.IsNullOrEmpty(run.GetProperty("currentStage").GetString()));
        Assert.Equal(JsonValueKind.String, run.GetProperty("startedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, run.GetProperty("completedAt").ValueKind);

        // Idempotency: the same key and body replay the run with 200; another body is 409.
        var replay = await SendAsync(consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, startBody, "ticket-4711");
        Assert.Equal((HttpStatusCode.OK, runId), (replay.Status, replay.Body.GetProperty("id").GetGuid()));
        Assert.Equal("true", replay.Response.Headers.GetValues("Idempotency-Replayed").Single());
        using (var conflict = Request(HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, startBody.Replace(Subject, "tenant-18", StringComparison.Ordinal), "ticket-4711"))
        {
            await Problems.AssertAsync(await consumer.SendAsync(conflict, Ct), HttpStatusCode.Conflict, "IDEMPOTENCY_CONFLICT");
        }

        // Start errors from the guide's table.
        await ExpectProblemAsync(consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, HttpStatusCode.Conflict, "RUN_ALREADY_ACTIVE", startBody);
        await ExpectProblemAsync(
            consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, HttpStatusCode.BadRequest, "INPUT_INVALID", "{\"pipeline\":\"" + pipeline + "\",\"inputs\":{\"ticket\":{}}}");
        await ExpectProblemAsync(
            consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, HttpStatusCode.BadRequest, "VALIDATION", $$"""{"pipeline":"{{pipeline}}","subject":"has space"}""");
        await ExpectProblemAsync(
            consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, HttpStatusCode.Conflict, "PACK_VERSION_UNAVAILABLE", $$"""{"pipeline":"{{pipeline}}","version":"9.9.9"}""");
        using (var big = Request(HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, $$"""{"pipeline":"{{pipeline}}","subject":"{{new string('x', 1024 * 1024)}}"}"""))
        {
            await Problems.AssertAsync(await consumer.SendAsync(big, Ct), HttpStatusCode.RequestEntityTooLarge, "VALIDATION");
        }

        // Follow the run: poll, the other reads, and the subject filter.
        var polled = await SendAsync(consumer, HttpMethod.Get, $"/v1/runs/{runId}", token);
        Assert.Equal((HttpStatusCode.OK, runId), (polled.Status, polled.Body.GetProperty("id").GetGuid()));
        foreach (var read in RunReads)
        {
            Assert.Equal(HttpStatusCode.OK, (await SendAsync(consumer, HttpMethod.Get, $"/v1/runs/{runId}/{read}", token)).Status);
        }

        var bySubject = await SendAsync(consumer, HttpMethod.Get, $"/v1/workflows/{slug}/runs?subject={Subject}", token);
        Assert.Equal(runId, Assert.Single(bySubject.Body.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        await ExpectProblemAsync(consumer, HttpMethod.Get, $"/v1/runs/{Guid.CreateVersion7()}", token, HttpStatusCode.NotFound, "NOT_FOUND");

        // A gate falls pending: the gate.pending delivery arrives signed and verifies with the guide's algorithm.
        var gateId = await AddPendingGateAsync(web, runId);
        var deliveries = await ProjectApi.ReadAsync<AppWebhookDeliveryListDto>(await owner.Client.GetAsync(new Uri($"{hookPath}/deliveries", UriKind.Relative), Ct));
        var pending = Assert.Single(deliveries.Items, d => d.EventType == "gate.pending");
        await DeliverAsync(web, pending.Id);
        var (headers, raw) = Received(receiver, pending.Id);
        Assert.Equal("gate.pending", headers["X-Tevrin-Event"]);
        Assert.True(GuideVerify(headers["X-Tevrin-Signature"], raw, [hook.Secret], Now));
        Assert.False(GuideVerify(headers["X-Tevrin-Signature"], [.. raw, (byte)' '], [hook.Secret], Now));
        Assert.False(GuideVerify(headers["X-Tevrin-Signature"], raw, [hook.Secret], Now + 301));
        Assert.DoesNotContain(TicketText, Encoding.UTF8.GetString(raw), StringComparison.Ordinal);
        using (var json = JsonDocument.Parse(raw))
        {
            var body = json.RootElement;
            Assert.Equal((pending.Id, "gate.pending"), (body.GetProperty("id").GetGuid(), body.GetProperty("type").GetString()));
            Assert.Equal(JsonValueKind.String, body.GetProperty("createdAt").ValueKind);
            Assert.Equal((appId, clientId), (body.GetProperty("app").GetProperty("id").GetGuid(), body.GetProperty("app").GetProperty("clientId").GetString()));
            Assert.Equal((slug, "1.0.0"), (body.GetProperty("workflow").GetProperty("slug").GetString(), body.GetProperty("workflow").GetProperty("version").GetString()));
            var runRef = body.GetProperty("run");
            Assert.Equal((runId, pipeline, Subject), (runRef.GetProperty("id").GetGuid(), runRef.GetProperty("pipeline").GetString(), runRef.GetProperty("subject").GetString()));
            Assert.Equal("waiting_on_gate", runRef.GetProperty("status").GetString());
            var gateRef = body.GetProperty("gate");
            Assert.Equal((gateId, "triage_approval"), (gateRef.GetProperty("id").GetGuid(), gateRef.GetProperty("type").GetString()));
            Assert.Equal(run.GetProperty("currentStage").GetString(), gateRef.GetProperty("stage").GetString());
        }

        // A test ping: a second within a minute of a pending one is 429; a ping has only id, type, createdAt and app.
        var ping = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(
            await owner.Client.PostAsync(new Uri($"{hookPath}/test", UriKind.Relative), null, Ct), HttpStatusCode.Accepted);
        using (var tooSoon = await owner.Client.PostAsync(new Uri($"{hookPath}/test", UriKind.Relative), null, Ct))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
        }

        await DeliverAsync(web, ping.Id);
        var (_, pingRaw) = Received(receiver, ping.Id);
        using (var json = JsonDocument.Parse(pingRaw))
        {
            Assert.Equal(PingFields, json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        }

        // Rotate the webhook secret: for 24 hours each delivery carries two v1 values, and either secret verifies.
        var rotated = await ProjectApi.ReadAsync<AppWebhookWithSecretDto>(await owner.Client.PostAsync(new Uri($"{hookPath}/rotate", UriKind.Relative), null, Ct));
        var ping2 = await ProjectApi.ReadAsync<AppWebhookDeliveryDto>(
            await owner.Client.PostAsync(new Uri($"{hookPath}/test", UriKind.Relative), null, Ct), HttpStatusCode.Accepted);
        await DeliverAsync(web, ping2.Id);
        var (rotatedHeaders, rotatedRaw) = Received(receiver, ping2.Id);
        Assert.Equal(2, rotatedHeaders["X-Tevrin-Signature"].Split(',').Count(p => p.TrimStart().StartsWith("v1=", StringComparison.Ordinal)));
        Assert.True(GuideVerify(rotatedHeaders["X-Tevrin-Signature"], rotatedRaw, [rotated.Secret], Now));
        Assert.True(GuideVerify(rotatedHeaders["X-Tevrin-Signature"], rotatedRaw, [hook.Secret], Now));
        var listed = await ProjectApi.ReadAsync<AppWebhookDeliveryListDto>(await owner.Client.GetAsync(new Uri($"{hookPath}/deliveries", UriKind.Relative), Ct));
        Assert.Equal(3, listed.Items.Count);

        // Decide a gate: find the pending one, approve with decidedBy; a second decision is 409.
        var gates = await SendAsync(consumer, HttpMethod.Get, $"/v1/runs/{runId}/gates", token);
        var pendingGate = gates.Body.EnumerateArray().Single(g => g.GetProperty("status").GetString() == "pending");
        Assert.Equal(gateId, pendingGate.GetProperty("id").GetGuid());
        await ExpectProblemAsync(
            consumer, HttpMethod.Post, $"/v1/runs/{runId}/gates/{gateId}/approve", token, HttpStatusCode.BadRequest, "VALIDATION",
            JsonSerializer.Serialize(new { decidedBy = new string('a', 201) }));
        var approved = await SendAsync(
            consumer, HttpMethod.Post, $"/v1/runs/{runId}/gates/{gateId}/approve", token, """{"comment":"Looks right","decidedBy":"sam@acme.test"}""");
        Assert.Equal(HttpStatusCode.OK, approved.Status);
        Assert.Equal(
            ("approved", $"app:{clientId}", "sam@acme.test", "Looks right"),
            (approved.Body.GetProperty("status").GetString(), approved.Body.GetProperty("decidedBy").GetString(),
             approved.Body.GetProperty("decidedByLabel").GetString(), approved.Body.GetProperty("comment").GetString()));
        await ExpectProblemAsync(consumer, HttpMethod.Post, $"/v1/runs/{runId}/gates/{gateId}/approve", token, HttpStatusCode.Conflict, "GATE_NOT_PENDING", "{}");
        await ExpectProblemAsync(consumer, HttpMethod.Post, $"/v1/runs/{runId}/gates/{gateId}/reject", token, HttpStatusCode.Conflict, "GATE_NOT_PENDING", "{}");

        // Read the artefacts: the list, then one version with its content (JSON text) and intact.
        var artifacts = await SendAsync(consumer, HttpMethod.Get, $"/v1/runs/{runId}/artifacts", token);
        Assert.Equal(HttpStatusCode.OK, artifacts.Status);
        var ticket = artifacts.Body.EnumerateArray().Single(a => a.GetProperty("key").GetString() == "ticket");
        Assert.Equal(1, ticket.GetProperty("versions")[0].GetProperty("version").GetInt32());
        var version = await SendAsync(consumer, HttpMethod.Get, $"/v1/runs/{runId}/artifacts/ticket/versions/1", token);
        Assert.Equal(HttpStatusCode.OK, version.Status);
        Assert.True(version.Body.GetProperty("intact").GetBoolean());
        Assert.Equal(TicketText, JsonDocument.Parse(version.Body.GetProperty("content").GetString()!).RootElement.GetProperty("text").GetString());
        await ExpectProblemAsync(consumer, HttpMethod.Get, $"/v1/runs/{runId}/artifacts/ticket/versions/9", token, HttpStatusCode.NotFound, "NOT_FOUND");

        // A finished run: cancel it, then any action on it is 409 RUN_NOT_ACTIVE.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(consumer, HttpMethod.Post, $"/v1/runs/{runId}/cancel", token)).Status);
        await ExpectProblemAsync(consumer, HttpMethod.Post, $"/v1/runs/{runId}/cancel", token, HttpStatusCode.Conflict, "RUN_NOT_ACTIVE");

        // Auth errors: no token is 401 with a bare Bearer challenge; a token without the pack's scope is 403 naming it.
        using (var anonymous = Request(HttpMethod.Get, "/v1/workflows", null))
        using (var response = await consumer.SendAsync(anonymous, Ct))
        {
            await Problems.AssertAsync(response, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
            Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        }

        using (var scopeless = Request(HttpMethod.Get, $"/v1/workflows/{slug}", unscoped))
        using (var response = await consumer.SendAsync(scopeless, Ct))
        {
            await Problems.AssertAsync(response, HttpStatusCode.Forbidden, "INSUFFICIENT_SCOPE");
            Assert.Contains($"scope=\"{scope}\"", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        }

        // Rotate the client secret: the old one stops working at once; the new one gets tokens.
        var newSecret = await ProjectApi.ReadAsync<DeveloperAppSecretDto>(await owner.Client.PostAsync(new Uri($"/api/apps/{appId}/secret", UriKind.Relative), null, Ct));
        var (oldStatus, oldBody) = await TokenAsync(auth, clientId, clientSecret, scope);
        Assert.Equal((HttpStatusCode.Unauthorized, "invalid_client"), (oldStatus, oldBody.GetProperty("error").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await TokenAsync(auth, clientId, newSecret.ClientSecret, scope)).Status);

        // The publisher blocks the app: its unexpired token is 403 ACCESS_REVOKED, and a new request is 403 ACCESS_BLOCKED.
        using (var block = await publisher.Owner.Client.PostAsync(new Uri($"{PackAccess(publisher)}/{appId}/block", UriKind.Relative), null, Ct))
        {
            Assert.True(block.IsSuccessStatusCode);
        }

        await ExpectProblemAsync(consumer, HttpMethod.Get, $"/v1/workflows/{slug}", token, HttpStatusCode.Forbidden, "ACCESS_REVOKED");
        await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync($"/api/apps/{appId}/access", new { packSlug = slug }, Ct), HttpStatusCode.Forbidden, "ACCESS_BLOCKED");

        // The owner disables the app: 403 APP_DISABLED.
        using (var disable = await owner.Client.PostAsync(new Uri($"/api/apps/{appId}/disable", UriKind.Relative), null, Ct))
        {
            Assert.True(disable.IsSuccessStatusCode);
        }

        await ExpectProblemAsync(consumer, HttpMethod.Get, "/v1/workflows", token, HttpStatusCode.Forbidden, "APP_DISABLED");
    }

    /// <summary>
    /// FR-493, FR-503: the guide's polling table says a run with a pending gate reads <c>waiting_on_gate</c> (the engine's
    /// derived status, D-0.7.0-28): on the run, and in the list filtered by that status (and not by <c>running</c>).
    /// </summary>
    [Fact]
    public async Task FR503_FR493_a_run_with_a_pending_gate_reads_waiting_on_gate_as_the_guide_says()
    {
        await using var consumerHost = new TevrinConsumerApiFactory(api.ConnectionString);
        using var consumer = consumerHost.CreateClient();
        var (fixture, slug) = await PublishedAsync(api);
        using var publisher = fixture;
        using var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutAsJsonAsync($"/api/apps/{app.App.Id}/llm", new { provider = "fake", model = "fake-model" }, Ct)).StatusCode);
        var token = TevrinConsumerApiFactory.Mint(app.App.ClientId, [ScopeRequestRules.PackScope(slug)]);
        var started = await SendAsync(consumer, HttpMethod.Post, $"/v1/workflows/{slug}/runs", token, $$"""{"pipeline":"{{slug}}.notes"}""");
        Assert.Equal(HttpStatusCode.Created, started.Status);
        var runId = started.Body.GetProperty("id").GetGuid();

        await AddPendingGateAsync(api, runId);

        var polled = await SendAsync(consumer, HttpMethod.Get, $"/v1/runs/{runId}", token);
        Assert.Equal("waiting_on_gate", polled.Body.GetProperty("status").GetString());
        var waiting = await SendAsync(consumer, HttpMethod.Get, $"/v1/workflows/{slug}/runs?status=waiting_on_gate", token);
        var listed = Assert.Single(waiting.Body.GetProperty("items").EnumerateArray());
        Assert.Equal((runId, "waiting_on_gate"), (listed.GetProperty("id").GetGuid(), listed.GetProperty("status").GetString()));
        var running = await SendAsync(consumer, HttpMethod.Get, $"/v1/workflows/{slug}/runs?status=running", token);
        Assert.Empty(running.Body.GetProperty("items").EnumerateArray());
    }
}
