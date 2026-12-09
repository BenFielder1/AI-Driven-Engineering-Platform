using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;
using Tevrin.Api.Features.Apps;
using Tevrin.Api.Features.Auth;
using Tevrin.Api.Features.Packs;
using Tevrin.Api.Features.Tokens;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Apps;

/// <summary>FR-486–FR-488, FR-523 (1.0.0, M102): published packs, apps and access requests for the access tests.</summary>
internal static class AppAccessApi
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string Access(Guid appId) => $"/api/apps/{appId}/access";

    public static string Secrets(Guid appId, string slug) => $"{Access(appId)}/{slug}/secrets";

    public static string PackAccess(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/access";

    public static string Invites(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/invites";

    public static string Listing(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/listing";

    public static string NewSlug() => $"a{Guid.NewGuid():N}"[..20];

    /// <summary>A pack published as 1.0.0 with <paramref name="visibility"/>, listed. <paramref name="build"/> adds components
    /// before the publish (the notes pipeline is always there).</summary>
    public static async Task<(ProjectFixture Fixture, string Slug)> PublishedAsync(
        WebApplicationFactory<Program> factory, string visibility = "public", Func<ProjectFixture, Task>? build = null)
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        if (build is not null)
        {
            await build(fixture);
        }

        var slug = NewSlug();
        await ProjectApi.ReadAsync<PackVersionDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/versions", new { version = "1.0.0", notes = "First", slug }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(
            Listing(fixture), new { visibility, status = "listed", summary = "Writes notes." }, Ct));
        return (fixture, slug);
    }

    public static async Task<CreatedDeveloperAppDto> CreateAppAsync(ApiSession owner, string? name = null)
    {
        using var response = await owner.Client.PostAsJsonAsync("/api/apps", new { name = name ?? $"app {Guid.NewGuid():N}"[..20] }, Ct);
        return await ProjectApi.ReadAsync<CreatedDeveloperAppDto>(response, HttpStatusCode.Created);
    }

    public static Task<HttpResponseMessage> RequestAsync(ApiSession owner, Guid appId, string slug) =>
        owner.Client.PostAsJsonAsync(Access(appId), new { packSlug = slug }, Ct);

    public static async Task<AppGrantDto> GrantAsync(ApiSession owner, Guid appId, string slug) =>
        await ProjectApi.ReadAsync<AppGrantDto>(await RequestAsync(owner, appId, slug), HttpStatusCode.Created);

    public static async Task VerifyAsync(WebApplicationFactory<Program> factory, ApiSession session)
    {
        using var admin = await ApiSession.AdminAsync(factory);
        await ProjectApi.ReadAsync<UserDto>(await admin.Client.PostAsync(new Uri($"/api/admin/users/{session.User!.Id}/verify-email", UriKind.Relative), null, Ct));
    }

    /// <summary>The OpenIddict client's permissions (a JSON array as stored).</summary>
    public static Task<string> PermissionsAsync(WebApplicationFactory<Program> factory, string clientId) =>
        ProjectApi.WithDbAsync(factory, async db => (await db.Set<OpenIddictEntityFrameworkCoreApplication<Guid>>().AsNoTracking()
            .SingleAsync(a => a.ClientId == clientId, Ct)).Permissions ?? "[]");

    public static async Task<string> PatAsync(ApiSession session)
    {
        using var response = await session.Client.PostAsJsonAsync("/api/me/tokens", new { name = "cli" }, Ct);
        return (await response.Content.ReadFromJsonAsync<CreatedApiTokenDto>(ApiSession.Json, Ct))!.Token;
    }

    public static async Task<List<AppGrantDto>> GrantsAsync(ApiSession owner, Guid appId) =>
        await ProjectApi.ReadAsync<List<AppGrantDto>>(await owner.Client.GetAsync(Access(appId), Ct));

    public static async Task<List<PackAccessAppDto>> PublisherViewAsync(ProjectFixture fixture) =>
        await ProjectApi.ReadAsync<List<PackAccessAppDto>>(await fixture.Owner.Client.GetAsync(PackAccess(fixture), Ct));
}
