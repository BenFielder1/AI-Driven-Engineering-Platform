using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Apps;
using Tevrin.Api.Features.Tokens;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.IntegrationTests.Apps;

/// <summary>FR-472, FR-473, FR-475 (1.0.0), SPEC §2, §6: <c>/api/apps…</c> on the API host.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class DeveloperAppEndpointTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR472_create_returns_the_client_id_and_the_secret_once_and_creates_the_client()
    {
        using var owner = await ApiSession.RegisterAsync(factory);

        var created = await CreateAsync(owner, "Acme bot", websiteUrl: "https://acme.example");

        Assert.StartsWith(DeveloperAppRules.ClientIdPrefix, created.App.ClientId, StringComparison.Ordinal);
        Assert.Matches("^tevrin_cs_[A-Za-z0-9_-]{43}$", created.ClientSecret);
        Assert.Equal(DeveloperAppStatus.Active, created.App.Status);
        Assert.Equal("https://acme.example", created.App.WebsiteUrl);
        Assert.EndsWith("/connect/token", created.App.Endpoints.TokenEndpoint, StringComparison.Ordinal);

        var listJson = await owner.Client.GetStringAsync(new Uri("/api/apps", UriKind.Relative), Ct);
        var detailJson = await owner.Client.GetStringAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct);
        Assert.Contains(created.App.ClientId, detailJson, StringComparison.Ordinal);
        Assert.DoesNotContain(created.ClientSecret, listJson, StringComparison.Ordinal);
        Assert.DoesNotContain(created.ClientSecret, detailJson, StringComparison.Ordinal);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var client = await db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreApplication<Guid>>().AsNoTracking()
            .SingleAsync(a => a.ClientId == created.App.ClientId, Ct);
        Assert.Equal("confidential", client.ClientType);
        Assert.NotEqual(created.ClientSecret, client.ClientSecret);
        Assert.Contains(await EventsAsync(db, EventTypes.AppRegistered), e => e.Payload.Contains(created.App.ClientId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR472_a_user_with_20_apps_gets_LIMIT_EXCEEDED()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        for (var i = 0; i < DeveloperAppRules.MaxAppsPerUser; i++)
        {
            await CreateAsync(owner, $"app {i}");
        }

        using var response = await owner.Client.PostAsJsonAsync("/api/apps", new { name = "one more" }, Ct);

        var problem = await Problems.AssertAsync(response, HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal(DeveloperAppRules.AppsLimit, problem.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task FR472_a_second_app_with_the_same_name_gets_CONFLICT_but_another_user_may_use_it()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        using var other = await ApiSession.RegisterAsync(factory);
        await CreateAsync(owner, "Acme bot");

        using var response = await owner.Client.PostAsJsonAsync("/api/apps", new { name = "acme BOT" }, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await CreateAsync(other, "Acme bot");
    }

    [Fact]
    public async Task FR472_invalid_fields_get_VALIDATION()
    {
        using var owner = await ApiSession.RegisterAsync(factory);

        using var response = await owner.Client.PostAsJsonAsync("/api/apps", new { name = " ", websiteUrl = "ftp://x" }, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR472_anonymous_callers_get_401_and_other_users_get_404()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        using var other = await ApiSession.RegisterAsync(factory);
        var created = await CreateAsync(owner, "Mine");
        using var anonymous = factory.CreateClient();

        using var list = await anonymous.GetAsync(new Uri("/api/apps", UriKind.Relative), Ct);
        using var get = await other.Client.GetAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct);
        using var delete = await other.Client.DeleteAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct);
        using var rotate = await other.Client.PostAsync(new Uri($"/api/apps/{created.App.Id}/secret", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        await Problems.AssertAsync(get, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(delete, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(rotate, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var others = await other.Client.GetFromJsonAsync<List<DeveloperAppDto>>("/api/apps", ApiSession.Json, Ct);
        Assert.Empty(others!);
    }

    [Fact]
    public async Task FR472_patch_changes_the_details_and_a_stale_version_gets_CONFLICT()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var created = await CreateAsync(owner, "Before", description: "old");

        using var first = await owner.Client.PatchAsJsonAsync($"/api/apps/{created.App.Id}", new { name = "After", description = "", version = created.App.Version }, Ct);
        var updated = await first.Content.ReadFromJsonAsync<DeveloperAppDetailDto>(ApiSession.Json, Ct);
        using var stale = await owner.Client.PatchAsJsonAsync($"/api/apps/{created.App.Id}", new { name = "Again", version = created.App.Version }, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("After", updated!.Name);
        Assert.Null(updated.Description);
        await Problems.AssertAsync(stale, HttpStatusCode.Conflict, ErrorCodes.Conflict);
    }

    [Fact]
    public async Task FR473_a_PAT_gets_403_FORBIDDEN_on_rotate_disable_enable_and_initial_access_tokens()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var created = await CreateAsync(owner, "Pat test");
        using var pat = ApiSession.BearerClient(factory, await PatAsync(owner));

        foreach (var path in new[] { $"/api/apps/{created.App.Id}/secret", $"/api/apps/{created.App.Id}/disable", $"/api/apps/{created.App.Id}/enable", "/api/apps/initial-access-tokens" })
        {
            using var response = await pat.PostAsync(new Uri(path, UriKind.Relative), null, Ct);
            await Problems.AssertAsync(response, HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        }

        using var list = await pat.GetAsync(new Uri("/api/apps", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    [Fact]
    public async Task FR473_FR477_rotate_disable_and_enable_write_audit_events_and_never_the_secret()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var created = await CreateAsync(owner, "Audited");
        var id = created.App.Id;

        using var rotate = await owner.Client.PostAsync(new Uri($"/api/apps/{id}/secret", UriKind.Relative), null, Ct);
        var secret = await rotate.Content.ReadFromJsonAsync<DeveloperAppSecretDto>(ApiSession.Json, Ct);
        using var disable = await owner.Client.PostAsync(new Uri($"/api/apps/{id}/disable", UriKind.Relative), null, Ct);
        var disabled = await disable.Content.ReadFromJsonAsync<DeveloperAppDetailDto>(ApiSession.Json, Ct);
        using var enable = await owner.Client.PostAsync(new Uri($"/api/apps/{id}/enable", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.OK, rotate.StatusCode);
        Assert.NotEqual(created.ClientSecret, secret!.ClientSecret);
        Assert.Equal(DeveloperAppStatus.Disabled, disabled!.Status);
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var events = (await db.Events.AsNoTracking().Where(e => e.ProjectId == null).ToListAsync(Ct))
            .Where(e => e.Payload.Contains(created.App.ClientId, StringComparison.Ordinal)).ToList();
        Assert.Contains(events, e => e.Type == EventTypes.AppSecretRotated && e.Actor == owner.User!.Id.ToString());
        Assert.Contains(events, e => e.Type == EventTypes.AppDisabled);
        Assert.Contains(events, e => e.Type == EventTypes.AppEnabled);
        Assert.All(events, e => Assert.DoesNotContain(secret.ClientSecret, e.Payload, StringComparison.Ordinal));
        Assert.All(events, e => Assert.DoesNotContain(created.ClientSecret, e.Payload, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR473_section_2_an_admin_reads_and_disables_any_app_but_cannot_enable_or_delete_it()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        using var admin = await ApiSession.AdminAsync(factory);
        var created = await CreateAsync(owner, "Watched");

        using var get = await admin.Client.GetAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct);
        using var disable = await admin.Client.PostAsync(new Uri($"/api/apps/{created.App.Id}/disable", UriKind.Relative), null, Ct);
        using var enable = await admin.Client.PostAsync(new Uri($"/api/apps/{created.App.Id}/enable", UriKind.Relative), null, Ct);
        using var delete = await admin.Client.DeleteAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        await Problems.AssertAsync(enable, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(delete, HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var app = await owner.Client.GetFromJsonAsync<DeveloperAppDetailDto>($"/api/apps/{created.App.Id}", ApiSession.Json, Ct);
        Assert.Equal(DeveloperAppStatus.Disabled, app!.Status);
    }

    [Fact]
    public async Task FR472_FR476_a_last_use_write_neither_conflicts_a_patch_nor_blocks_a_delete()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var created = await CreateAsync(owner, "Busy");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            // What the auth host does on each token (AppLastUsedHandler).
            var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
            await db.DeveloperApps.Where(a => a.Id == created.App.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.LastUsedAt, DateTimeOffset.UtcNow), Ct);
        }

        using var patch = await owner.Client.PatchAsJsonAsync($"/api/apps/{created.App.Id}", new { name = "Still busy", version = created.App.Version }, Ct);
        using var delete = await owner.Client.DeleteAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }

    [Fact]
    public async Task FR472_delete_removes_the_app_and_its_client()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var created = await CreateAsync(owner, "Short-lived");

        using var response = await owner.Client.DeleteAsync(new Uri($"/api/apps/{created.App.Id}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        Assert.False(await db.DeveloperApps.AnyAsync(a => a.Id == created.App.Id, Ct));
        Assert.False(await db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreApplication<Guid>>().AnyAsync(a => a.ClientId == created.App.ClientId, Ct));
        Assert.Contains(await EventsAsync(db, EventTypes.AppDeleted), e => e.Payload.Contains(created.App.ClientId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR475_an_initial_access_token_is_returned_once_stored_hashed_for_one_hour_and_at_most_five()
    {
        using var owner = await ApiSession.RegisterAsync(factory);

        var tokens = new List<CreatedInitialAccessTokenDto>();
        for (var i = 0; i < InitialAccessTokenRules.MaxUnexpiredPerUser; i++)
        {
            using var response = await owner.Client.PostAsync(new Uri("/api/apps/initial-access-tokens", UriKind.Relative), null, Ct);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            tokens.Add((await response.Content.ReadFromJsonAsync<CreatedInitialAccessTokenDto>(ApiSession.Json, Ct))!);
        }

        using var sixth = await owner.Client.PostAsync(new Uri("/api/apps/initial-access-tokens", UriKind.Relative), null, Ct);

        var problem = await Problems.AssertAsync(sixth, HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal(InitialAccessTokenRules.Limit, problem.GetProperty("reason").GetString());
        var first = tokens[0];
        Assert.Matches("^tevrin_iat_[A-Za-z0-9_-]{43}$", first.Token);
        Assert.EndsWith("/connect/register", first.RegistrationEndpoint, StringComparison.Ordinal);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var stored = await db.InitialAccessTokens.AsNoTracking().SingleAsync(t => t.Id == first.Id, Ct);
        Assert.Equal(InitialAccessTokenRules.Hash(first.Token), stored.TokenHash);
        Assert.Equal(TimeSpan.FromHours(1), stored.ExpiresAt - stored.CreatedAt);
        Assert.Null(stored.UsedAt);
    }

    private static async Task<CreatedDeveloperAppDto> CreateAsync(ApiSession session, string name, string? description = null, string? websiteUrl = null)
    {
        using var response = await session.Client.PostAsJsonAsync("/api/apps", new { name, description, websiteUrl }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedDeveloperAppDto>(ApiSession.Json, Ct))!;
    }

    /// <summary>The events of a type (payloads are jsonb, so they're filtered in memory).</summary>
    private static Task<List<Tevrin.Engine.Domain.Entities.AuditEvent>> EventsAsync(TevrinDbContext db, string type) =>
        db.Events.AsNoTracking().Where(e => e.Type == type).ToListAsync(Ct);

    private static async Task<string> PatAsync(ApiSession session)
    {
        using var response = await session.Client.PostAsJsonAsync("/api/me/tokens", new { name = "cli" }, Ct);
        return (await response.Content.ReadFromJsonAsync<CreatedApiTokenDto>(ApiSession.Json, Ct))!.Token;
    }
}
