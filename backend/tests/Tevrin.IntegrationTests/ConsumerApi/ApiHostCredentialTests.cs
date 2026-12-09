using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.AuthServer;
using Tevrin.IntegrationTests.Live;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Live;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.ConsumerApi;

/// <summary>
/// FR-489 and FR-499 (1.0.0, M103) on the <c>api</c> host: an OAuth access token from the auth host is never a credential
/// there, and events another host commits and announces with <c>NOTIFY tevrin_live</c> reach <c>api</c>'s SignalR groups
/// through <see cref="Tevrin.Api.Features.Live.LiveRelayListener"/>. In the rest shard (namespace <c>ConsumerApi</c>).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ApiHostCredentialTests(TevrinApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR489_an_access_token_is_not_a_credential_on_api()
    {
        await using var auth = new TevrinAuthFactory(api.ConnectionString);
        using var authClient = auth.CreateClient();
        var (fixture, slug) = await PublishedAsync(api);
        using (fixture)
        using (var owner = await ApiSession.RegisterAsync(api))
        {
            var app = await CreateAppAsync(owner);
            await GrantAsync(owner, app.App.Id, slug);
            using var tokenRequest = TevrinAuthFactory.TokenRequest(app.App.ClientId, app.ClientSecret, ScopeRequestRules.PackScope(slug));
            using var tokenResponse = await authClient.SendAsync(tokenRequest, Ct);
            Assert.Equal(HttpStatusCode.OK, tokenResponse.StatusCode);
            using var issued = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(Ct));
            var accessToken = issued.RootElement.GetProperty("access_token").GetString()!;

            // No cookies: the bearer token is the only credential sent, on the session route and an owner route.
            using var client = api.CreateClient();
            foreach (var path in new[] { "/api/auth/me", "/api/apps" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                using var response = await client.SendAsync(request, Ct);
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{path} answered {(int)response.StatusCode}");
            }
        }
    }

    [Fact]
    public async Task FR499_an_event_notified_by_another_host_reaches_apis_hub_group()
    {
        using var fixture = await ProjectApi.FixtureAsync(api);
        var projectId = fixture.Project.Id;

        // One extra host on the shared database, with the relay listening (the collection's host has it off). Its hub
        // client is reached only through the relay: the event is written through the collection's host, whose own
        // SignalR publisher pushes to its own hub, not this one.
        await using var relayHost = api.WithWebHostBuilder(b => b.UseSetting("Live:Relay:Enabled", "true"));
        await using var live = await LiveClient.ConnectAsync(relayHost, fixture.Owner);
        await live.JoinAsync(projectId);

        AuditEvent written;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            written = db.AddEvent(EventTypes.ArtifactCreated, projectId, new { artifactId = Guid.NewGuid() }, "system", DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(Ct);
        }

        // What the consumer API does after its commit. The listener may still be opening its LISTEN connection when the
        // host has just started, so the notification is repeated (with the same ids) until the message arrives.
        var notifier = new PostgresLiveNotifier(
            api.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PostgresLiveNotifier>.Instance);
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);
        JsonElement? message = null;
        while (message is null && DateTimeOffset.UtcNow < deadline)
        {
            await notifier.PublishAsync([written], Ct);
            message = await live.NextOfTypeAsync(EventTypes.ArtifactCreated, TimeSpan.FromSeconds(1));
        }

        Assert.NotNull(message);
        Assert.Equal(written.Id.ToString(), message.Value.GetProperty("id").GetString());
        Assert.Equal(projectId.ToString(), message.Value.GetProperty("projectId").GetString());
    }
}
