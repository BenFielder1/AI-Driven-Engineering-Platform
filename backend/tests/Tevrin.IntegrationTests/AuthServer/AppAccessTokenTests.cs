using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tevrin.Api.Features.Packs;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-482, FR-486, FR-487, §4.109, §4.110 (1.0.0, M102): a grant gives the app's client the scope at the auth host at once,
/// and removing it, blocking the app or removing the owner's email from the invite list refuses the next token request
/// for that scope with <c>invalid_scope</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AppAccessTokenTests(TevrinApiFactory api) : IAsyncLifetime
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

    private async Task<(HttpStatusCode Status, string? Error, string? Scope)> TokenAsync(string clientId, string secret, string scope)
    {
        using var request = TevrinAuthFactory.TokenRequest(clientId, secret, scope);
        using var response = await _client.SendAsync(request, Ct);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return (
            response.StatusCode,
            body.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null,
            body.RootElement.TryGetProperty("scope", out var granted) ? granted.GetString() : null);
    }

    [Fact]
    public async Task FR486_FR487_a_granted_scope_is_issued_and_after_removal_it_is_invalid_scope()
    {
        var (_, slug) = await PublishedAsync(api);
        using var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        var scope = ScopeRequestRules.PackScope(slug);
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_scope", null), await TokenAsync(app.App.ClientId, app.ClientSecret, scope));

        await GrantAsync(owner, app.App.Id, slug);
        Assert.Equal((HttpStatusCode.OK, null, scope), await TokenAsync(app.App.ClientId, app.ClientSecret, scope));

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"{Access(app.App.Id)}/{slug}", Ct)).StatusCode);
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_scope", null), await TokenAsync(app.App.ClientId, app.ClientSecret, scope));
    }

    [Fact]
    public async Task FR487_S4_109_a_blocked_app_gets_invalid_scope()
    {
        var (fixture, slug) = await PublishedAsync(api);
        using var owner = await ApiSession.RegisterAsync(api);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        var scope = ScopeRequestRules.PackScope(slug);

        await ProjectApi.ReadAsync<PackAccessAppDto>(
            await fixture.Owner.Client.PostAsync(new Uri($"{PackAccess(fixture)}/{app.App.Id}/block", UriKind.Relative), null, Ct));

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_scope", null), await TokenAsync(app.App.ClientId, app.ClientSecret, scope));
    }

    [Fact]
    public async Task FR486_S4_108_turning_the_listing_private_makes_an_uninvited_owners_token_request_invalid_scope()
    {
        var domain = $"{Guid.NewGuid():N}.test";
        var (fixture, slug) = await PublishedAsync(api);
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), new { emails = new[] { $"ana@{domain}" } }, Ct));
        using var ana = await ApiSession.RegisterAsync(api, $"ana@{domain}");
        using var eve = await ApiSession.RegisterAsync(api, $"eve@other-{domain}");
        await VerifyAsync(api, ana);
        var anaApp = await CreateAppAsync(ana);
        var eveApp = await CreateAppAsync(eve);
        await GrantAsync(ana, anaApp.App.Id, slug);
        await GrantAsync(eve, eveApp.App.Id, slug);
        var scope = ScopeRequestRules.PackScope(slug);

        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "private", status = "listed" }, Ct));

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_scope", null), await TokenAsync(eveApp.App.ClientId, eveApp.ClientSecret, scope));
        Assert.Equal((HttpStatusCode.OK, null, scope), await TokenAsync(anaApp.App.ClientId, anaApp.ClientSecret, scope));
    }

    [Fact]
    public async Task FR482_removing_the_owners_email_from_the_invite_list_makes_the_next_token_request_invalid_scope()
    {
        var domain = $"{Guid.NewGuid():N}.test";
        var (fixture, slug) = await PublishedAsync(api, "private");
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), new { emails = new[] { $"ana@{domain}" } }, Ct));
        using var ana = await ApiSession.RegisterAsync(api, $"ana@{domain}");
        await VerifyAsync(api, ana);
        var app = await CreateAppAsync(ana);
        await GrantAsync(ana, app.App.Id, slug);
        var scope = ScopeRequestRules.PackScope(slug);
        Assert.Equal(HttpStatusCode.OK, (await TokenAsync(app.App.ClientId, app.ClientSecret, scope)).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync($"{Invites(fixture)}/{Uri.EscapeDataString($"ana@{domain}")}", Ct)).StatusCode);

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_scope", null), await TokenAsync(app.App.ClientId, app.ClientSecret, scope));
    }
}
