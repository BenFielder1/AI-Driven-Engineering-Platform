using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Apps;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Access;
using static Tevrin.IntegrationTests.Apps.AppAccessApi;

namespace Tevrin.IntegrationTests.Apps;

/// <summary>
/// FR-481, FR-482, FR-486, FR-487, FR-488, §4.108, §4.109 (1.0.0, M102): requesting, removing, blocking and revoking an
/// app's access (<c>/api/apps/{appId}/access</c>, <c>…/pack/access</c>), with the client's scope permission following the
/// grant in the same transaction.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AppAccessTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Permission(string slug) => $"scp:pack:{slug}";

    [Fact]
    public async Task FR486_a_visible_listed_pack_is_granted_at_once_and_a_repeat_is_a_200_no_op()
    {
        var (_, slug) = await PublishedAsync(factory);
        using var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);

        var first = await RequestAsync(owner, app.App.Id, slug);
        var grant = await ProjectApi.ReadAsync<AppGrantDto>(first, HttpStatusCode.Created);
        Assert.Equal((slug, $"pack:{slug}", AppPackAccessState.Active, false), (grant.Slug, grant.Scope, grant.State, grant.Official));
        Assert.EndsWith($"/api/apps/{app.App.Id}/access/{slug}", first.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Contains(Permission(slug), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);

        var again = await ProjectApi.ReadAsync<AppGrantDto>(await RequestAsync(owner, app.App.Id, slug));
        // The first answer carries the in-memory time (100 ns ticks); the repeat reads PostgreSQL's (1 µs).
        Assert.Equal(AppPackAccessState.Active, again.State);
        Assert.InRange((again.GrantedAt - grant.GrantedAt).Duration(), TimeSpan.Zero, TimeSpan.FromMicroseconds(1));
        Assert.Equal(slug, Assert.Single(await GrantsAsync(owner, app.App.Id)).Slug);
        var detail = await ProjectApi.ReadAsync<DeveloperAppDetailDto>(await owner.Client.GetAsync($"/api/apps/{app.App.Id}", Ct));
        Assert.Equal(1, detail.WorkflowCount);

        var events = (await ProjectApi.WithDbAsync(factory, db => db.Events.AsNoTracking().Where(e => e.Type == EventTypes.AppAccessChanged).ToListAsync(Ct)))
            .Where(e => e.Payload.Contains(app.App.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Contains("\"granted\"", Assert.Single(events).Payload, StringComparison.Ordinal);
        Assert.Null(events[0].ProjectId);
    }

    [Fact]
    public async Task FR486_an_official_pack_is_requested_by_its_pack_id()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);

        var grant = await GrantAsync(owner, app.App.Id, "careers");

        Assert.Equal(("pack:careers", true), (grant.Scope, grant.Official));
        Assert.Contains(Permission("careers"), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR486_S4_108_each_row_of_the_table_is_granted_or_refused_as_listed()
    {
        var domain = $"{Guid.NewGuid():N}.test";
        var (fixture, slug) = await PublishedAsync(factory, "private");
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(
            Invites(fixture), new { emails = new[] { $"Ana@{domain}", $"raj@{domain}" } }, Ct));
        using var ana = await ApiSession.RegisterAsync(factory, $"ana@{domain}");
        using var raj = await ApiSession.RegisterAsync(factory, $"raj@{domain}");
        using var rajDev = await ApiSession.RegisterAsync(factory, $"raj+dev@{domain}");
        using var eve = await ApiSession.RegisterAsync(factory, $"eve@other-{domain}");
        await VerifyAsync(factory, ana);
        await VerifyAsync(factory, rajDev);
        await VerifyAsync(factory, eve);

        await GrantAsync(ana, (await CreateAppAsync(ana)).App.Id, slug);
        foreach (var hidden in new[] { raj, rajDev, eve })
        {
            await Problems.AssertAsync(await RequestAsync(hidden, (await CreateAppAsync(hidden)).App.Id, slug), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        }

        await GrantAsync(fixture.Viewer, (await CreateAppAsync(fixture.Viewer)).App.Id, slug);

        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "private", status = "unlisted" }, Ct));
        var late = await CreateAppAsync(ana);
        await Problems.AssertAsync(await RequestAsync(ana, late.App.Id, slug), HttpStatusCode.Conflict, ErrorCodes.PackNotListed);
    }

    [Fact]
    public async Task FR486_requests_are_validated_owned_and_signed_in()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        using var other = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);

        await Problems.AssertAsync(await RequestAsync(owner, app.App.Id, "no-such-pack"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await owner.Client.PostAsJsonAsync(Access(app.App.Id), new { packSlug = " " }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await RequestAsync(other, app.App.Id, "careers"), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await other.Client.GetAsync(Access(app.App.Id), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await other.Client.DeleteAsync($"{Access(app.App.Id)}/careers", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        using var anonymous = new ApiSession(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.Client.GetAsync(Access(app.App.Id), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RequestAsync(anonymous, app.App.Id, "careers")).StatusCode);
    }

    [Fact]
    public async Task FR486_an_app_holds_at_most_50_active_grants()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            var packs = Enumerable.Range(0, AppAccessRules.MaxActiveGrants)
                .Select(i => new PackRecord { Kind = PackKind.User, Slug = NewSlug(), Title = $"Filler {i}", CreatedAt = DateTimeOffset.UtcNow })
                .ToList();
            db.Packs.AddRange(packs);
            db.AppPackAccess.AddRange(packs.Select(p => new AppPackAccess
            {
                AppId = app.App.Id,
                PackId = p.Id,
                State = AppPackAccessState.Active,
                GrantedAt = DateTimeOffset.UtcNow,
                ChangedAt = DateTimeOffset.UtcNow,
                ChangedBy = "test",
            }));
            await db.SaveChangesAsync(Ct);
        });

        var full = await Problems.AssertAsync(await RequestAsync(owner, app.App.Id, "careers"), HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);

        Assert.Equal(AppAccessRules.GrantsLimit, full.GetProperty("reason").GetString());
        Assert.DoesNotContain(Permission("careers"), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR487_the_owner_removes_a_grant_the_scope_goes_at_once_and_it_can_be_requested_again()
    {
        var (_, slug) = await PublishedAsync(factory);
        using var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"{Access(app.App.Id)}/{slug}", Ct)).StatusCode);
        Assert.Equal(AppPackAccessState.Removed, Assert.Single(await GrantsAsync(owner, app.App.Id)).State);
        Assert.DoesNotContain(Permission(slug), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"{Access(app.App.Id)}/{slug}", Ct)).StatusCode);
        await Problems.AssertAsync(await owner.Client.DeleteAsync($"{Access(app.App.Id)}/careers", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        await GrantAsync(owner, app.App.Id, slug);
        Assert.Contains(Permission(slug), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR487_S4_109_the_packs_Owner_blocks_and_unblocks_an_app()
    {
        var (fixture, slug) = await PublishedAsync(factory);
        using var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        var block = $"{PackAccess(fixture)}/{app.App.Id}/block";
        var unblock = $"{PackAccess(fixture)}/{app.App.Id}/unblock";

        await Problems.AssertAsync(await fixture.Viewer.Client.PostAsync(new Uri(block, UriKind.Relative), null, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Contributor.Client.PostAsync(new Uri(block, UriKind.Relative), null, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Outsider.Client.PostAsync(new Uri(block, UriKind.Relative), null, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        var blocked = await ProjectApi.ReadAsync<PackAccessAppDto>(await fixture.Owner.Client.PostAsync(new Uri(block, UriKind.Relative), null, Ct));
        Assert.Equal(AppPackAccessState.Blocked, blocked.State);
        Assert.DoesNotContain(Permission(slug), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);
        await ProjectApi.ReadAsync<PackAccessAppDto>(await fixture.Owner.Client.PostAsync(new Uri(block, UriKind.Relative), null, Ct));
        await Problems.AssertAsync(await RequestAsync(owner, app.App.Id, slug), HttpStatusCode.Forbidden, ErrorCodes.AccessBlocked);
        await Problems.AssertAsync(await owner.Client.DeleteAsync($"{Access(app.App.Id)}/{slug}", Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);

        var unblocked = await ProjectApi.ReadAsync<PackAccessAppDto>(await fixture.Owner.Client.PostAsync(new Uri(unblock, UriKind.Relative), null, Ct));
        Assert.Equal(AppPackAccessState.Removed, unblocked.State);
        Assert.DoesNotContain(Permission(slug), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);
        await Problems.AssertAsync(await fixture.Owner.Client.PostAsync(new Uri(unblock, UriKind.Relative), null, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        await GrantAsync(owner, app.App.Id, slug);

        using var stranger = await ApiSession.RegisterAsync(factory);
        var never = await CreateAppAsync(stranger);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsync(new Uri($"{PackAccess(fixture)}/{never.App.Id}/block", UriKind.Relative), null, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsync(new Uri($"{PackAccess(fixture)}/{Guid.NewGuid()}/block", UriKind.Relative), null, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR488_the_publisher_sees_the_apps_with_access_and_no_client_id_run_or_secret()
    {
        var (fixture, slug) = await PublishedAsync(factory);
        using var owner = await ApiSession.RegisterAsync(factory, name: "Consumer Person");
        var app = await CreateAppAsync(owner, "Consumer app");
        await GrantAsync(owner, app.App.Id, slug);

        using var response = await fixture.Owner.Client.GetAsync(PackAccess(fixture), Ct);
        var json = await response.Content.ReadAsStringAsync(Ct);
        var listed = await ProjectApi.ReadAsync<List<PackAccessAppDto>>(response);

        var row = Assert.Single(listed);
        Assert.Equal((app.App.Id, "Consumer app", "Consumer Person", AppPackAccessState.Active), (row.AppId, row.AppName, row.OwnerName, row.State));
        Assert.Equal(("1.0.0", 0), (Assert.Single(row.RunsLast30Days).Version, row.RunsLast30Days[0].Runs));
        Assert.DoesNotContain(app.App.ClientId, json, StringComparison.Ordinal);
        Assert.DoesNotContain(app.ClientSecret, json, StringComparison.Ordinal);
        Assert.DoesNotContain(owner.User!.Email, json, StringComparison.OrdinalIgnoreCase);

        await Problems.AssertAsync(await fixture.Viewer.Client.GetAsync(PackAccess(fixture), Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync(PackAccess(fixture), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR481_S4_109_withdrawing_revokes_every_grant_and_a_restore_needs_a_new_request()
    {
        var (fixture, slug) = await PublishedAsync(factory);
        using var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);

        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/withdraw", UriKind.Relative), null, Ct));

        Assert.Equal(AppPackAccessState.Revoked, Assert.Single(await GrantsAsync(owner, app.App.Id)).State);
        Assert.DoesNotContain(Permission(slug), await PermissionsAsync(factory, app.App.ClientId), StringComparison.Ordinal);
        var events = (await ProjectApi.WithDbAsync(factory, db => db.Events.AsNoTracking().Where(e => e.Type == EventTypes.AppAccessChanged).ToListAsync(Ct)))
            .Where(e => e.Payload.Contains(app.App.Id.ToString(), StringComparison.OrdinalIgnoreCase) && e.Payload.Contains("\"revoked\"", StringComparison.Ordinal))
            .ToList();
        Assert.Contains("\"withdrawn\"", Assert.Single(events).Payload, StringComparison.Ordinal);

        // FR-481: restored is unlisted, and the grant stays revoked until the app asks again.
        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/restore", UriKind.Relative), null, Ct));
        Assert.Equal(AppPackAccessState.Revoked, Assert.Single(await GrantsAsync(owner, app.App.Id)).State);
        await Problems.AssertAsync(await RequestAsync(owner, app.App.Id, slug), HttpStatusCode.Conflict, ErrorCodes.PackNotListed);
        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "public", status = "listed" }, Ct));
        Assert.Equal(AppPackAccessState.Active, (await GrantAsync(owner, app.App.Id, slug)).State);
    }

    [Fact]
    public async Task FR482_removing_an_invite_revokes_that_accounts_grants_but_not_a_members()
    {
        var domain = $"{Guid.NewGuid():N}.test";
        var (fixture, slug) = await PublishedAsync(factory, "private");
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(
            Invites(fixture), new { emails = new[] { $"ana@{domain}", fixture.Viewer.User!.Email } }, Ct));
        using var ana = await ApiSession.RegisterAsync(factory, $"ana@{domain}");
        await VerifyAsync(factory, ana);
        await VerifyAsync(factory, fixture.Viewer);
        var anaApp = await CreateAppAsync(ana);
        var viewerApp = await CreateAppAsync(fixture.Viewer);
        await GrantAsync(ana, anaApp.App.Id, slug);
        await GrantAsync(fixture.Viewer, viewerApp.App.Id, slug);

        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync($"{Invites(fixture)}/{Uri.EscapeDataString($"ANA@{domain}")}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync($"{Invites(fixture)}/{Uri.EscapeDataString(fixture.Viewer.User.Email)}", Ct)).StatusCode);

        Assert.Equal(AppPackAccessState.Revoked, Assert.Single(await GrantsAsync(ana, anaApp.App.Id)).State);
        Assert.DoesNotContain(Permission(slug), await PermissionsAsync(factory, anaApp.App.ClientId), StringComparison.Ordinal);
        await Problems.AssertAsync(await RequestAsync(ana, anaApp.App.Id, slug), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        // The Viewer still sees the private listing as a member, so the Viewer's app keeps its access.
        Assert.Equal(AppPackAccessState.Active, Assert.Single(await GrantsAsync(fixture.Viewer, viewerApp.App.Id)).State);
        Assert.Contains(Permission(slug), await PermissionsAsync(factory, viewerApp.App.ClientId), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR486_S4_108_turning_the_listing_private_revokes_an_uninvited_owners_app_and_keeps_an_invited_ones()
    {
        var domain = $"{Guid.NewGuid():N}.test";
        var (fixture, slug) = await PublishedAsync(factory);
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), new { emails = new[] { $"ana@{domain}" } }, Ct));
        using var ana = await ApiSession.RegisterAsync(factory, $"ana@{domain}");
        using var eve = await ApiSession.RegisterAsync(factory, $"eve@other-{domain}");
        await VerifyAsync(factory, ana);
        var anaApp = await CreateAppAsync(ana);
        var eveApp = await CreateAppAsync(eve);
        await GrantAsync(ana, anaApp.App.Id, slug);
        await GrantAsync(eve, eveApp.App.Id, slug);

        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "private", status = "listed" }, Ct));

        Assert.Equal(AppPackAccessState.Revoked, Assert.Single(await GrantsAsync(eve, eveApp.App.Id)).State);
        Assert.DoesNotContain(Permission(slug), await PermissionsAsync(factory, eveApp.App.ClientId), StringComparison.Ordinal);
        await Problems.AssertAsync(await RequestAsync(eve, eveApp.App.Id, slug), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await eve.Client.GetAsync(Secrets(eveApp.App.Id, slug), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var events = (await ProjectApi.WithDbAsync(factory, db => db.Events.AsNoTracking().Where(e => e.Type == EventTypes.AppAccessChanged).ToListAsync(Ct)))
            .Where(e => e.Payload.Contains(eveApp.App.Id.ToString(), StringComparison.OrdinalIgnoreCase) && e.Payload.Contains("\"revoked\"", StringComparison.Ordinal))
            .ToList();
        Assert.Contains("\"made_private\"", Assert.Single(events).Payload, StringComparison.Ordinal);

        Assert.Equal(AppPackAccessState.Active, Assert.Single(await GrantsAsync(ana, anaApp.App.Id)).State);
        Assert.Contains(Permission(slug), await PermissionsAsync(factory, anaApp.App.ClientId), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await ana.Client.GetAsync(Secrets(anaApp.App.Id, slug), Ct)).StatusCode);

        // Unlisting (still public to ana) keeps existing access (FR-480).
        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "private", status = "unlisted" }, Ct));
        Assert.Equal(AppPackAccessState.Active, Assert.Single(await GrantsAsync(ana, anaApp.App.Id)).State);
    }

    [Fact]
    public async Task FR472_deleting_an_app_deletes_its_grants()
    {
        var (fixture, slug) = await PublishedAsync(factory);
        using var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"/api/apps/{app.App.Id}", Ct)).StatusCode);

        Assert.False(await ProjectApi.WithDbAsync(factory, db => db.AppPackAccess.AnyAsync(a => a.AppId == app.App.Id, Ct)));
        Assert.Empty(await PublisherViewAsync(fixture));
    }
}
