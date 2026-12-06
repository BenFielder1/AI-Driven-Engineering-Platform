using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Apps;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>FR-472, FR-473, FR-476, §4.110 "disabled app" (1.0.0): apps created through <c>/api/apps</c> get tokens from
/// the auth host; a rotated secret, a disabled app and a deleted app get <c>invalid_client</c>.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class DeveloperAppTokenTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        _client = _auth.CreateClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _auth.DisposeAsync();
    }

    [Fact]
    public async Task FR472_FR476_a_new_app_gets_a_token_and_its_last_use_is_recorded()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var created = await CreateAsync(owner, "Token app");

        var (status, _) = await TokenAsync(created.App.ClientId, created.ClientSecret);

        Assert.Equal(HttpStatusCode.OK, status);
        var app = await owner.Client.GetFromJsonAsync<DeveloperAppDetailDto>($"/api/apps/{created.App.Id}", ApiSession.Json, Ct);
        Assert.NotNull(app!.LastUsedAt);
    }

    [Fact]
    public async Task FR473_a_rotated_secret_stops_the_old_one_at_once_and_the_new_one_works()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var created = await CreateAsync(owner, "Rotated");
        Assert.Equal(HttpStatusCode.OK, (await TokenAsync(created.App.ClientId, created.ClientSecret)).Status);

        using var rotate = await owner.Client.PostAsync(new Uri($"/api/apps/{created.App.Id}/secret", UriKind.Relative), null, Ct);
        var secret = (await rotate.Content.ReadFromJsonAsync<DeveloperAppSecretDto>(ApiSession.Json, Ct))!.ClientSecret;

        var (oldStatus, oldBody) = await TokenAsync(created.App.ClientId, created.ClientSecret);
        Assert.Equal(HttpStatusCode.Unauthorized, oldStatus);
        Assert.Equal("invalid_client", oldBody.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.OK, (await TokenAsync(created.App.ClientId, secret)).Status);
    }

    [Fact]
    public async Task FR473_section_4_110_a_disabled_app_gets_invalid_client_and_an_audit_event_until_enabled()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var created = await CreateAsync(owner, "Disabled");
        using (await owner.Client.PostAsync(new Uri($"/api/apps/{created.App.Id}/disable", UriKind.Relative), null, Ct))
        {
        }

        var (status, body) = await TokenAsync(created.App.ClientId, created.ClientSecret);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("invalid_client", body.GetProperty("error").GetString());
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            Assert.Contains(
                await db.Events.AsNoTracking().Where(e => e.Type == EventTypes.AppClientAuthFailed).ToListAsync(Ct),
                e => e.Payload.Contains(created.App.ClientId, StringComparison.Ordinal));
        }

        using (await owner.Client.PostAsync(new Uri($"/api/apps/{created.App.Id}/enable", UriKind.Relative), null, Ct))
        {
        }

        Assert.Equal(HttpStatusCode.OK, (await TokenAsync(created.App.ClientId, created.ClientSecret)).Status);
    }

    [Fact]
    public async Task FR472_a_deleted_apps_client_id_gets_invalid_client()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var created = await CreateAsync(owner, "Deleted");
        using (await owner.Client.DeleteAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct))
        {
        }

        var (status, body) = await TokenAsync(created.App.ClientId, created.ClientSecret);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("invalid_client", body.GetProperty("error").GetString());
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> TokenAsync(string clientId, string secret)
    {
        using var request = TevrinAuthFactory.TokenRequest(clientId, secret);
        using var response = await _client.SendAsync(request, Ct);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (response.StatusCode, doc.RootElement.Clone());
    }

    private static async Task<CreatedDeveloperAppDto> CreateAsync(ApiSession session, string name)
    {
        using var response = await session.Client.PostAsJsonAsync("/api/apps", new { name }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedDeveloperAppDto>(ApiSession.Json, Ct))!;
    }
}
