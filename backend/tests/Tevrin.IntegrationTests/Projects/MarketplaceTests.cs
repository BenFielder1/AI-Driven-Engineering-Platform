using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Admin;
using Tevrin.Api.Features.Auth;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-482, FR-483, FR-485, §4.108 (1.0.0, M101): a pack's private invite list (<c>…/pack/invites</c>), verified email
/// (<c>/api/auth/verify-email</c>, the admin's mark) and the marketplace (<c>/api/marketplace</c>).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class MarketplaceTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Invites(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/invites";

    private static string Listing(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/listing";

    private static object EmailsBody(params string[] emails) => new { emails };

    private static string NewSlug() => $"m{Guid.NewGuid():N}"[..20];

    /// <summary>A published pack (private, listed) with the tags <paramref name="tags"/>.</summary>
    private static async Task<(ProjectFixture Fixture, string Slug)> PublishedAsync(WebApplicationFactory<Program> app, string visibility = "private", params string[] tags)
    {
        var fixture = await UserPackApi.BlankFixtureAsync(app);
        await UserPackApi.BuildAsync(fixture);
        var slug = NewSlug();
        await ProjectApi.ReadAsync<PackVersionDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/versions", new { version = "1.0.0", notes = "First", slug }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(
            Listing(fixture), new { visibility, status = "listed", summary = "Writes notes.", tags }, Ct));
        return (fixture, slug);
    }

    private async Task VerifyAsync(ApiSession session)
    {
        using var admin = await ApiSession.AdminAsync(factory);
        await ProjectApi.ReadAsync<UserDto>(await admin.Client.PostAsync(new Uri($"/api/admin/users/{session.User!.Id}/verify-email", UriKind.Relative), null, Ct));
    }

    private static async Task<List<MarketplaceListingDto>> BrowseAsync(ApiSession session, string query = "") =>
        (await ProjectApi.ReadAsync<PagedResult<MarketplaceListingDto>>(await session.Client.GetAsync($"/api/marketplace?limit=100{query}", Ct))).Items.ToList();

    private static Task<List<Job>> QueuedJobsAsync(WebApplicationFactory<Program> app, string type, string payloadPart) =>
        ProjectApi.WithDbAsync(app, async db => (await db.Jobs.AsNoTracking().Where(j => j.Type == type && j.Status == JobStatus.Queued).ToListAsync(Ct))
            .Where(j => j.Payload.Contains(payloadPart, StringComparison.OrdinalIgnoreCase)).ToList());

    [Fact]
    public async Task FR482_the_Owner_adds_lists_and_removes_invites()
    {
        var (fixture, _) = await PublishedAsync(factory);
        var owner = fixture.Owner.Client;

        var list = await ProjectApi.ReadAsync<List<PackInviteDto>>(await owner.PostAsJsonAsync(Invites(fixture), EmailsBody(" Ana@Acme.test ", "raj@acme.test", "ana@acme.test"), Ct));
        Assert.Equal(["Ana@Acme.test", "raj@acme.test"], list.Select(i => i.Email));
        Assert.All(list, i => Assert.Equal(fixture.Owner.User!.Id, i.AddedBy));

        var again = await ProjectApi.ReadAsync<List<PackInviteDto>>(await owner.PostAsJsonAsync(Invites(fixture), EmailsBody("ANA@acme.test"), Ct));
        Assert.Equal(2, again.Count);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"{Invites(fixture)}/{Uri.EscapeDataString("ana@ACME.test")}", Ct)).StatusCode);
        var after = await ProjectApi.ReadAsync<List<PackInviteDto>>(await owner.GetAsync(Invites(fixture), Ct));
        Assert.Equal(["raj@acme.test"], after.Select(i => i.Email));
        await Problems.AssertAsync(await owner.DeleteAsync($"{Invites(fixture)}/{Uri.EscapeDataString("ana@acme.test")}", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        // The payload is jsonb: filter it in memory (a LIKE on jsonb doesn't exist in PostgreSQL).
        var events = (await ProjectApi.WithDbAsync(factory, db => db.Events.AsNoTracking()
                .Where(e => e.Type == EventTypes.PackInviteAdded || e.Type == EventTypes.PackInviteRemoved)
                .ToListAsync(Ct)))
            .Where(e => e.Payload.Contains(fixture.Project.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Equal((1, 1), (events.Count(e => e.Type == EventTypes.PackInviteAdded), events.Count(e => e.Type == EventTypes.PackInviteRemoved)));
        Assert.All(events, e => Assert.Null(e.ProjectId));
    }

    [Fact]
    public async Task FR482_only_Owners_see_or_change_invites_and_addresses_are_validated()
    {
        var (fixture, _) = await PublishedAsync(factory);

        await Problems.AssertAsync(await fixture.Viewer.Client.GetAsync(Invites(fixture), Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.PostAsJsonAsync(Invites(fixture), EmailsBody("a@acme.test"), Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await fixture.Outsider.Client.GetAsync(Invites(fixture), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(
            await fixture.Contributor.Client.DeleteAsync($"{Invites(fixture)}/a%40acme.test", Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody("ok@acme.test", "nope"), Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody(), Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        using var anonymous = new ApiSession(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.Client.GetAsync(Invites(fixture), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR482_a_pack_invites_at_most_200_addresses()
    {
        var (fixture, _) = await PublishedAsync(factory);
        var packId = (await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.GetAsync(Listing(fixture), Ct))).PackId;
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            db.PackInvites.AddRange(Enumerable.Range(0, 199).Select(i => new PackInvite { PackId = packId, Email = $"u{i}@acme.test", AddedAt = DateTimeOffset.UtcNow }));
            await db.SaveChangesAsync(Ct);
        });

        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody("last@acme.test"), Ct));
        var full = await Problems.AssertAsync(
            await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody("more@acme.test"), Ct), HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal(PackInviteRules.Limit, full.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task FR482_with_SMTP_a_new_invite_to_a_published_pack_sends_one_notice_with_the_listing_link()
    {
        var app = NotificationTestApp.For(factory);
        var (fixture, slug) = await PublishedAsync(app.Factory);
        var address = $"notice-{Guid.NewGuid():N}@acme.test";

        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody(address), Ct));
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody(address.ToUpperInvariant()), Ct));

        var job = Assert.Single(await QueuedJobsAsync(app.Factory, PlatformJobTypes.PackInviteNotice, address));
        await AgentJobs.RunAsync(app.Factory, job);
        var sent = Assert.Single(app.Email.Sent, m => m.To == address);
        Assert.Contains($"/marketplace/{slug}", sent.TextBody, StringComparison.Ordinal);

        // One notice per (pack, address) ever: removing and adding it again queues none.
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync($"{Invites(fixture)}/{Uri.EscapeDataString(address)}", Ct)).StatusCode);
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody(address), Ct));
        Assert.Empty(await QueuedJobsAsync(app.Factory, PlatformJobTypes.PackInviteNotice, address));
    }

    [Fact]
    public async Task FR482_without_SMTP_an_invite_queues_no_email()
    {
        var (fixture, _) = await PublishedAsync(factory);
        var address = $"quiet-{Guid.NewGuid():N}@acme.test";

        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(Invites(fixture), EmailsBody(address), Ct));

        Assert.Empty(await QueuedJobsAsync(factory, PlatformJobTypes.PackInviteNotice, address));
    }

    [Fact]
    public async Task S4_108_each_row_of_the_table_sees_the_private_listing_or_404s()
    {
        var domain = $"{Guid.NewGuid():N}.test";
        var (fixture, slug) = await PublishedAsync(factory);
        await ProjectApi.ReadAsync<List<PackInviteDto>>(await fixture.Owner.Client.PostAsJsonAsync(
            Invites(fixture), EmailsBody($"Ana@{domain}", $"raj@{domain}"), Ct));

        using var ana = await ApiSession.RegisterAsync(factory, $"ana@{domain}");
        using var raj = await ApiSession.RegisterAsync(factory, $"raj@{domain}");
        using var rajDev = await ApiSession.RegisterAsync(factory, $"raj+dev@{domain}");
        using var eve = await ApiSession.RegisterAsync(factory, $"eve@other-{domain}");
        await VerifyAsync(ana);
        await VerifyAsync(rajDev);
        await VerifyAsync(eve);
        var detail = $"/api/marketplace/{slug}";

        var seen = await ProjectApi.ReadAsync<MarketplaceListingDetailDto>(await ana.Client.GetAsync(detail, Ct));
        Assert.Equal((ListingSight.Invited, PackListingStatus.Listed), (seen.Listing.SeenAs, seen.Status));
        var byName = $"&search={Uri.EscapeDataString(fixture.Project.Name)}";
        Assert.Contains(await BrowseAsync(ana, byName), l => l.Slug == slug);
        foreach (var hidden in new[] { raj, rajDev, eve })
        {
            await Problems.AssertAsync(await hidden.Client.GetAsync(detail, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
            Assert.DoesNotContain(await BrowseAsync(hidden, byName), l => l.Slug == slug);
        }

        var viewer = await ProjectApi.ReadAsync<MarketplaceListingDetailDto>(await fixture.Viewer.Client.GetAsync(detail, Ct));
        Assert.Equal(ListingSight.Member, viewer.Listing.SeenAs);

        // FR-483: raj's invite matches once his email is verified.
        await VerifyAsync(raj);
        Assert.Equal(ListingSight.Invited, (await ProjectApi.ReadAsync<MarketplaceListingDetailDto>(await raj.Client.GetAsync(detail, Ct))).Listing.SeenAs);

        // The unlisted row: by direct link, not in browse.
        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PutAsJsonAsync(Listing(fixture), new { visibility = "private", status = "unlisted" }, Ct));
        var unlisted = await ProjectApi.ReadAsync<MarketplaceListingDetailDto>(await ana.Client.GetAsync(detail, Ct));
        Assert.Equal(PackListingStatus.Unlisted, unlisted.Status);
        Assert.DoesNotContain(await BrowseAsync(ana, byName), l => l.Slug == slug);

        // FR-482: removing an address hides the listing at once.
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync($"{Invites(fixture)}/{Uri.EscapeDataString($"ana@{domain}")}", Ct)).StatusCode);
        await Problems.AssertAsync(await ana.Client.GetAsync(detail, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR485_the_listing_page_shows_the_detail_and_versions_with_notes_and_withdrawn_is_404()
    {
        var (fixture, slug) = await PublishedAsync(factory, "public");
        using var stranger = await ApiSession.RegisterAsync(factory);

        var page = await ProjectApi.ReadAsync<MarketplaceListingDetailDto>(await stranger.Client.GetAsync($"/api/marketplace/{slug}", Ct));
        Assert.Equal((slug, "1.0.0", false, ListingSight.Public), (page.Listing.Slug, page.Listing.LatestVersion, page.Listing.Official, page.Listing.SeenAs));
        Assert.Equal("Test User", page.Listing.Publisher);
        Assert.Equal($"pack:{slug}", page.Detail!.Scope);
        Assert.Equal(("1.0.0", "First"), (Assert.Single(page.Versions).Version, page.Versions[0].Notes));

        await ProjectApi.ReadAsync<PackListingDto>(await fixture.Owner.Client.PostAsync(new Uri($"{UserPackApi.PackPath(fixture)}/withdraw", UriKind.Relative), null, Ct));
        await Problems.AssertAsync(await stranger.Client.GetAsync($"/api/marketplace/{slug}", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await fixture.Owner.Client.GetAsync($"/api/marketplace/{slug}", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await stranger.Client.GetAsync("/api/marketplace/no-such-pack", Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR485_searching_for_a_tag_shows_only_visible_listings_with_that_tag()
    {
        var tag = $"t{Guid.NewGuid():N}"[..12];
        var (_, visible) = await PublishedAsync(factory, "public", tag);
        await PublishedAsync(factory, "private", tag); // hidden from this user: never in the results
        var (other, untagged) = await PublishedAsync(factory, "public");
        using var user = await ApiSession.RegisterAsync(factory);

        Assert.Equal([visible], (await BrowseAsync(user, $"&tag={tag}")).Select(l => l.Slug));
        Assert.Equal([visible], (await BrowseAsync(user, $"&search={tag}")).Select(l => l.Slug));
        Assert.Equal([untagged], (await BrowseAsync(user, $"&filter=public&search={Uri.EscapeDataString(other.Project.Name)}")).Select(l => l.Slug));
        Assert.Empty(await BrowseAsync(user, $"&filter=official&search={Uri.EscapeDataString(other.Project.Name)}"));

        var official = await BrowseAsync(user, "&filter=official");
        Assert.All(official, l => Assert.Equal(("Tevrin", true), (l.Publisher, l.Official)));
        Assert.Contains(official, l => l.Slug == "coach");
        Assert.DoesNotContain(await BrowseAsync(user, "&filter=private_invited"), l => l.Slug == visible);

        var paged = await ProjectApi.ReadAsync<PagedResult<MarketplaceListingDto>>(await user.Client.GetAsync("/api/marketplace?limit=1&page=1", Ct));
        Assert.Single(paged.Items);
        Assert.True(paged.Total >= 3);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.Client.GetAsync("/api/marketplace?filter=nope", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.Client.GetAsync("/api/marketplace?limit=101", Ct)).StatusCode);

        using var anonymous = new ApiSession(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.Client.GetAsync("/api/marketplace", Ct)).StatusCode);
    }

    [Fact]
    public async Task FR485_an_official_pack_shows_its_pipelines_at_the_product_version()
    {
        using var user = await ApiSession.RegisterAsync(factory);

        var coach = await ProjectApi.ReadAsync<MarketplaceListingDetailDto>(await user.Client.GetAsync("/api/marketplace/coach", Ct));
        Assert.Equal(("Tevrin", ProductVersion.Current, true), (coach.Listing.Publisher, coach.Listing.LatestVersion, coach.Listing.Official));
        Assert.Equal("pack:coach", coach.Detail!.Scope);
        Assert.NotEmpty(coach.Detail.Pipelines);
        Assert.Equal(ProductVersion.Current, Assert.Single(coach.Versions).Version);
    }

    [Fact]
    public async Task FR483_without_SMTP_asking_for_a_link_is_CONFLICT_and_providers_say_so()
    {
        using var user = await ApiSession.RegisterAsync(factory);
        Assert.False(user.User!.EmailVerified);

        var providers = await ProjectApi.ReadAsync<AuthProvidersDto>(await user.Client.GetAsync("/api/auth/providers", Ct));
        Assert.False(providers.EmailVerification);
        await Problems.AssertAsync(await user.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);

        using var anonymous = new ApiSession(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct)).StatusCode);
    }

    [Fact]
    public async Task FR483_a_link_verifies_the_email_once_and_then_is_LINK_USED()
    {
        var app = NotificationTestApp.For(factory);
        using var user = await ApiSession.RegisterAsync(app.Factory);
        var email = user.User!.Email;

        Assert.True((await ProjectApi.ReadAsync<AuthProvidersDto>(await user.Client.GetAsync("/api/auth/providers", Ct))).EmailVerification);
        Assert.Equal(HttpStatusCode.Accepted, (await user.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct)).StatusCode);
        var job = Assert.Single(await QueuedJobsAsync(app.Factory, PlatformJobTypes.EmailVerification, user.User.Id.ToString()));
        Assert.DoesNotContain("token", job.Payload, StringComparison.OrdinalIgnoreCase);
        await AgentJobs.RunAsync(app.Factory, job);

        var message = Assert.Single(app.Email.Sent, m => m.To == email);
        Assert.Contains("/verify-email#token=", message.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("?token=", message.TextBody, StringComparison.Ordinal);
        var token = message.TextBody.Split("#token=")[1].Split(['\r', '\n'])[0];
        Assert.False(await ProjectApi.WithDbAsync(app.Factory, db => db.EmailVerificationLinks.AnyAsync(l => l.TokenHash == token, Ct)));

        using var anonymous = new ApiSession(app.Factory);
        var confirm = await anonymous.Client.PostAsJsonAsync("/api/auth/verify-email/confirm", new { token = Uri.UnescapeDataString(token) }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        Assert.True((await ProjectApi.ReadAsync<UserDto>(await user.Client.GetAsync("/api/auth/me", Ct))).EmailVerified);

        await Problems.AssertAsync(
            await anonymous.Client.PostAsJsonAsync("/api/auth/verify-email/confirm", new { token = Uri.UnescapeDataString(token) }, Ct), HttpStatusCode.Gone, ErrorCodes.LinkUsed);
        await Problems.AssertAsync(
            await anonymous.Client.PostAsJsonAsync("/api/auth/verify-email/confirm", new { token = new string('a', 43) }, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await user.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct), HttpStatusCode.Conflict, ErrorCodes.Conflict);
        // The payload is jsonb: filter it in memory (a LIKE on jsonb doesn't exist in PostgreSQL).
        var verified = await ProjectApi.WithDbAsync(app.Factory, db => db.Events.AsNoTracking()
            .Where(e => e.Type == EventTypes.EmailVerified).Select(e => e.Payload).ToListAsync(Ct));
        Assert.Single(verified, payload => payload.Contains(user.User.Id.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task FR483_an_expired_link_is_LINK_EXPIRED()
    {
        var app = NotificationTestApp.For(factory);
        using var user = await ApiSession.RegisterAsync(app.Factory);
        Assert.Equal(HttpStatusCode.Accepted, (await user.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct)).StatusCode);
        await AgentJobs.RunAsync(app.Factory, Assert.Single(await QueuedJobsAsync(app.Factory, PlatformJobTypes.EmailVerification, user.User!.Id.ToString())));
        var token = Assert.Single(app.Email.Sent, m => m.To == user.User.Email).TextBody.Split("#token=")[1].Split(['\r', '\n'])[0];
        await ProjectApi.WithDbAsync(app.Factory, db => db.EmailVerificationLinks
            .Where(l => l.UserId == user.User.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct));

        await Problems.AssertAsync(
            await user.Client.PostAsJsonAsync("/api/auth/verify-email/confirm", new { token = Uri.UnescapeDataString(token) }, Ct), HttpStatusCode.Gone, ErrorCodes.LinkExpired);
        Assert.False((await ProjectApi.ReadAsync<UserDto>(await user.Client.GetAsync("/api/auth/me", Ct))).EmailVerified);
    }

    [Fact]
    public async Task FR483_an_admin_marks_an_email_verified()
    {
        using var user = await ApiSession.RegisterAsync(factory);
        using var admin = await ApiSession.AdminAsync(factory);
        var path = $"/api/admin/users/{user.User!.Id}/verify-email";

        Assert.True((await ProjectApi.ReadAsync<UserDto>(await admin.Client.PostAsync(new Uri(path, UriKind.Relative), null, Ct))).EmailVerified);
        Assert.True((await ProjectApi.ReadAsync<UserDto>(await admin.Client.PostAsync(new Uri(path, UriKind.Relative), null, Ct))).EmailVerified);
        Assert.True((await ProjectApi.ReadAsync<UserDto>(await user.Client.GetAsync("/api/auth/me", Ct))).EmailVerified);
        var listed = await ProjectApi.ReadAsync<PagedResult<AdminUserDto>>(await admin.Client.GetAsync($"/api/admin/users?search={Uri.EscapeDataString(user.User.Email)}", Ct));
        Assert.True(Assert.Single(listed.Items).EmailVerified);

        await Problems.AssertAsync(await admin.Client.PostAsync(new Uri($"/api/admin/users/{Guid.NewGuid()}/verify-email", UriKind.Relative), null, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.Client.PostAsync(new Uri(path, UriKind.Relative), null, Ct)).StatusCode);
    }

    [Fact]
    public async Task FR483_verification_emails_are_capped_per_day_RATE_LIMITED_and_a_new_link_expires_the_old_one()
    {
        var app = NotificationTestApp.For(factory);
        using var user = await ApiSession.RegisterAsync(app.Factory);
        var userId = user.User!.Id;
        Assert.Equal(HttpStatusCode.Accepted, (await user.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct)).StatusCode);
        await AgentJobs.RunAsync(app.Factory, Assert.Single(await QueuedJobsAsync(app.Factory, PlatformJobTypes.EmailVerification, userId.ToString())));
        var first = Assert.Single(app.Email.Sent, m => m.To == user.User.Email).TextBody.Split("#token=")[1].Split(['\r', '\n'])[0];
        Assert.Equal(HttpStatusCode.Accepted, (await user.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct)).StatusCode);
        await AgentJobs.RunAsync(app.Factory, Assert.Single(await QueuedJobsAsync(app.Factory, PlatformJobTypes.EmailVerification, userId.ToString())));

        await Problems.AssertAsync(
            await user.Client.PostAsJsonAsync("/api/auth/verify-email/confirm", new { token = first }, Ct), HttpStatusCode.Gone, ErrorCodes.LinkExpired);

        await ProjectApi.WithDbAsync(app.Factory, async db =>
        {
            db.EmailVerificationLinks.AddRange(Enumerable.Range(0, 3).Select(i => new EmailVerificationLink
            {
                UserId = userId,
                Email = user.User.Email,
                TokenHash = $"{i}{Guid.NewGuid():N}{Guid.NewGuid():N}"[..64],
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                CreatedAt = DateTimeOffset.UtcNow,
            }));
            await db.SaveChangesAsync(Ct);
        });
        await Problems.AssertAsync(
            await user.Client.PostAsync(new Uri("/api/auth/verify-email", UriKind.Relative), null, Ct), HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
    }
}
