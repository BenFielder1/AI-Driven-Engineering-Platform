using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Packs;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-479, FR-480, FR-481, FR-484, FR-522 (1.0.0, M101): publishing a user pack (<c>…/pack/versions</c>), its listing
/// (<c>…/pack/listing</c>), withdrawing and restoring it, the official packs' listings and who provides a secret.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class PackPublishingTests(TevrinApiFactory factory)
{
    private static readonly string[] Tags = ["Notes", "writing"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Versions(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/versions";

    private static string Listing(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/listing";

    private static string NewSlug() => $"p{Guid.NewGuid():N}"[..20];

    private async Task<(ProjectFixture Fixture, string Slug)> PublishedAsync()
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        var slug = NewSlug();
        await ProjectApi.ReadAsync<PackVersionDto>(
            await fixture.Owner.Client.PostAsJsonAsync(Versions(fixture), new { version = "1.0.0", notes = "First", slug }, Ct), HttpStatusCode.Created);
        return (fixture, slug);
    }

    [Fact]
    public async Task FR479_the_first_publish_sets_the_slug_creates_the_scope_and_a_private_listing()
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(fixture);
        var slug = NewSlug();

        var response = await fixture.Owner.Client.PostAsJsonAsync(Versions(fixture), new { version = "1.0.0", notes = " First release ", slug }, Ct);

        var version = await ProjectApi.ReadAsync<PackVersionDto>(response, HttpStatusCode.Created);
        Assert.Equal(("1.0.0", PackVersionState.Published, "First release"), (version.Version, version.State, version.Notes));
        Assert.Equal(fixture.Owner.User!.Id, version.PublishedBy);
        Assert.Matches("^[0-9a-f]{64}$", version.ContentHash);
        Assert.NotNull(response.Headers.Location);

        var listing = await ProjectApi.ReadAsync<PackListingDto>(await fixture.Viewer.Client.GetAsync(Listing(fixture), Ct));
        Assert.Equal((slug, true, PackListingVisibility.Private, PackListingStatus.Listed, "1.0.0"), (listing.Slug, listing.Exists, listing.Visibility, listing.Status, listing.LatestVersion));
        Assert.Equal($"pack:{slug}", listing.Detail!.Scope);
        Assert.Equal($"{slug}.notes", Assert.Single(listing.Detail.Pipelines).Id);

        var (scope, events) = await ProjectApi.WithDbAsync(factory, async db =>
        {
            await using var services = factory.Services.CreateAsyncScope();
            var scopes = services.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
            return (
                await scopes.FindByNameAsync($"pack:{slug}", Ct),
                await db.Events.AsNoTracking().CountAsync(e => e.ProjectId == fixture.Project.Id && e.Type == EventTypes.PackVersionPublished, Ct));
        });
        Assert.NotNull(scope);
        Assert.Equal(1, events);
    }

    [Fact]
    public async Task FR479_versions_must_be_x_y_z_and_greater_and_the_content_must_change()
    {
        var (fixture, slug) = await PublishedAsync();
        var client = fixture.Owner.Client;

        await Problems.AssertAsync(await client.PostAsJsonAsync(Versions(fixture), new { version = "1.2" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.VersionInvalid);
        await Problems.AssertAsync(await client.PostAsJsonAsync(Versions(fixture), new { version = "1.0.0" }, Ct), HttpStatusCode.Conflict, ErrorCodes.VersionNotGreater);
        await Problems.AssertAsync(await client.PostAsJsonAsync(Versions(fixture), new { version = "1.1.0" }, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync(
            await client.PostAsJsonAsync(Versions(fixture), new { version = "1.1.0", slug = slug + "x" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await client.GetAsync($"{UserPackApi.PackPath(fixture)}/agents/writer", Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(await client.PutAsJsonAsync(
            $"{UserPackApi.PackPath(fixture)}/agents/writer", new { title = agent.Title, prompt = "Write a longer note.", version = agent.Version }, Ct));
        await ProjectApi.ReadAsync<PackVersionDto>(await client.PostAsJsonAsync(Versions(fixture), new { version = "1.1.0" }, Ct), HttpStatusCode.Created);

        var versions = await ProjectApi.ReadAsync<List<PackVersionDto>>(await fixture.Viewer.Client.GetAsync(Versions(fixture), Ct));
        Assert.Equal(["1.1.0", "1.0.0"], versions.Select(v => v.Version));
    }

    [Fact]
    public async Task FR479_a_slug_taken_by_another_pack_or_reserved_is_PACK_SLUG_TAKEN()
    {
        var (_, slug) = await PublishedAsync();
        var other = await UserPackApi.BlankFixtureAsync(factory);
        await UserPackApi.BuildAsync(other);

        await Problems.AssertAsync(
            await other.Owner.Client.PostAsJsonAsync(Versions(other), new { version = "1.0.0", slug }, Ct), HttpStatusCode.Conflict, ErrorCodes.PackSlugTaken);
        await Problems.AssertAsync(
            await other.Owner.Client.PostAsJsonAsync(Versions(other), new { version = "1.0.0", slug = "coach" }, Ct), HttpStatusCode.Conflict, ErrorCodes.PackSlugTaken);
        await Problems.AssertAsync(
            await other.Owner.Client.PostAsJsonAsync(Versions(other), new { version = "1.0.0" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR479_an_empty_pack_is_PACK_INVALID_and_only_the_Owner_publishes()
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);

        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(Versions(fixture), new { version = "1.0.0", slug = NewSlug() }, Ct), HttpStatusCode.Conflict, ErrorCodes.PackInvalid);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(Versions(fixture), new { version = "1.0.0", slug = NewSlug() }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync(Versions(fixture), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Versions(fixture), Ct)).StatusCode);
        await Problems.AssertAsync(await fixture.Owner.Client.GetAsync($"/api/engine-projects/{Guid.NewGuid()}/pack/versions", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR480_the_Owner_edits_the_listing_within_its_limits()
    {
        var (fixture, _) = await PublishedAsync();
        var current = await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.GetAsync(Listing(fixture), Ct));

        var updated = await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(
            Listing(fixture),
            new { visibility = "public", status = "unlisted", summary = "Writes notes", description = "# Notes", tags = Tags, version = current.Version },
            Ct));
        Assert.Equal((PackListingVisibility.Public, PackListingStatus.Unlisted, "Writes notes"), (updated.Visibility, updated.Status, updated.Summary));
        Assert.Equal(["notes", "writing"], updated.Tags);

        await Problems.AssertAsync(
            await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "public", status = "listed", summary = new string('s', 161) }, Ct),
            HttpStatusCode.BadRequest,
            ErrorCodes.Validation);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "public", status = "withdrawn" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "public", status = "listed", version = current.Version }, Ct),
            HttpStatusCode.Conflict,
            ErrorCodes.Conflict);
        await Problems.AssertAsync(
            await fixture.Viewer.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "public", status = "listed" }, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task FR481_withdrawing_a_version_and_the_pack_and_restoring_it()
    {
        var (fixture, _) = await PublishedAsync();
        var client = fixture.Owner.Client;

        var withdrawn = await ProjectApi.ReadAsync<PackVersionDto>(await client.PostAsync(new Uri($"{Versions(fixture)}/1.0.0/withdraw", UriKind.Relative), null, Ct));
        Assert.Equal(PackVersionState.Withdrawn, withdrawn.State);
        await Problems.AssertAsync(await client.PostAsync(new Uri($"{Versions(fixture)}/1.0.0/withdraw", UriKind.Relative), null, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync(await client.PostAsync(new Uri($"{Versions(fixture)}/9.0.0/withdraw", UriKind.Relative), null, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Null((await ProjectApi.ReadAsync<PackListingDto>(await client.GetAsync(Listing(fixture), Ct))).Detail);

        var pack = await ProjectApi.ReadAsync<PackListingDto>(await client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/withdraw", UriKind.Relative), null, Ct));
        Assert.Equal(PackListingStatus.Withdrawn, pack.Status);
        await Problems.AssertAsync(await client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/withdraw", UriKind.Relative), null, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await Problems.AssertAsync(
            await client.PutAsJsonAsync(Listing(fixture), new { visibility = "public", status = "listed" }, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);

        var unavailable = await ProjectApi.WithDbAsync(factory, async db =>
        {
            await using var services = factory.Services.CreateAsyncScope();
            var resolver = new PackVersionResolver(services.ServiceProvider.GetRequiredService<TevrinDbContext>());
            return await resolver.ResolveAsync(pack.PackId, null, Ct);
        });
        Assert.Equal(ErrorCodes.PackVersionUnavailable, unavailable.Error!.Code);

        // FR-441: draft runs in the publisher's own project are unaffected by the withdrawal.
        Assert.Equal(HttpStatusCode.Created, (await UserPackApi.StartAsync(fixture)).StatusCode);

        var restored = await ProjectApi.ReadAsync<PackListingDto>(await client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/restore", UriKind.Relative), null, Ct));
        Assert.Equal(PackListingStatus.Unlisted, restored.Status);
        await Problems.AssertAsync(await client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/restore", UriKind.Relative), null, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
    }

    [Fact]
    public async Task FR481_withdraw_before_the_first_publish_is_CONFLICT_and_a_published_project_cant_be_deleted()
    {
        var blank = await UserPackApi.BlankFixtureAsync(factory);
        await Problems.AssertAsync(
            await blank.Owner.Client.PostAsync(new Uri($"{UserPackApi.PackPath(blank)}/withdraw", UriKind.Relative), null, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);

        var (fixture, _) = await PublishedAsync();
        await Problems.AssertAsync(await fixture.Owner.Client.DeleteAsync(new Uri(fixture.Path, UriKind.Relative), Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await fixture.Owner.Client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/withdraw", UriKind.Relative), null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync(new Uri(fixture.Path, UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR481_a_project_whose_listing_was_edited_before_the_first_publish_can_be_deleted()
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await ProjectApi.ReadAsync<PackListingDto>(
            await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "public", status = "listed", summary = "Soon" }, Ct));

        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync(new Uri(fixture.Path, UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR484_the_official_sync_is_idempotent_and_an_admin_unlists_an_official_pack()
    {
        int again = await ProjectApi.WithDbAsync(factory, async db =>
        {
            await using var services = factory.Services.CreateAsyncScope();
            var scopes = services.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
            await OfficialPackSync.RunAsync(db, scopes, DateTimeOffset.UtcNow, Ct);
            return await OfficialPackSync.RunAsync(db, scopes, DateTimeOffset.UtcNow, Ct);
        });
        Assert.Equal(0, again);

        var admin = await ApiSession.AdminAsync(factory);
        var official = await ProjectApi.ReadAsync<List<OfficialPackListingDto>>(await admin.Client.GetAsync("/api/admin/official-packs", Ct));
        Assert.Equal(["careers", "coach", "forecasting", "markets", "studio"], official.Select(o => o.Slug).Order(StringComparer.Ordinal));
        Assert.All(official, o => Assert.Equal(("Tevrin", PackListingVisibility.Public), (o.Publisher, o.Visibility)));

        var unlisted = await ProjectApi.ReadAsync<OfficialPackListingDto>(await admin.Client.PostAsync(new Uri("/api/admin/official-packs/markets/unlist", UriKind.Relative), null, Ct));
        Assert.Equal(PackListingStatus.Unlisted, unlisted.Status);
        Assert.Equal(0, await ProjectApi.WithDbAsync(factory, async db =>
        {
            await using var services = factory.Services.CreateAsyncScope();
            return await OfficialPackSync.RunAsync(db, services.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>(), DateTimeOffset.UtcNow, Ct);
        }));
        var relisted = await ProjectApi.ReadAsync<OfficialPackListingDto>(await admin.Client.PostAsync(new Uri("/api/admin/official-packs/markets/list", UriKind.Relative), null, Ct));
        Assert.Equal(PackListingStatus.Listed, relisted.Status);

        await Problems.AssertAsync(await admin.Client.PostAsync(new Uri("/api/admin/official-packs/acme/unlist", UriKind.Relative), null, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var user = await ApiSession.RegisterAsync(factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.GetAsync("/api/admin/official-packs", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR522_a_data_source_base_secret_cant_be_consumer_provided()
    {
        var fixture = await UserPackApi.BlankFixtureAsync(factory);
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            var packId = await db.Packs.Where(p => p.ProjectId == fixture.Project.Id).Select(p => p.Id).SingleAsync(Ct);
            db.PackRules.Add(new PackRule
            {
                PackId = packId,
                Key = "acme-data",
                Type = UserPackRuleType.Fetch,
                Title = "Acme",
                Definition = """{"key":"acme-data","type":"fetch","base":"secret(\"ACME_BASE\")","requests":[{"name":"a","path":"/a"}]}""",
            });
            await db.SaveChangesAsync(Ct);
        });

        await Problems.AssertAsync(
            await fixture.Owner.Client.PatchAsJsonAsync($"{UserPackApi.PackPath(fixture)}/secrets/ACME_BASE", new { providedBy = "consumer" }, Ct),
            HttpStatusCode.Conflict,
            ErrorCodes.Conflict);
        var either = await fixture.Owner.Client.PatchAsJsonAsync($"{UserPackApi.PackPath(fixture)}/secrets/OTHER_KEY", new { description = "Your key", providedBy = "either" }, Ct);
        Assert.Equal(PackSecretProvider.Either, (await ProjectApi.ReadAsync<PackSecretDto>(either)).ProvidedBy);
    }
}
