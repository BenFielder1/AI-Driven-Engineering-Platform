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
/// FR-523 (1.0.0, M102): an app's own values for a granted workflow's secrets
/// (<c>/api/apps/{appId}/access/{slug}/secrets[/{name}]</c>). The pack's tool sends <c>CRM_TOKEN</c> (consumer-provided)
/// and <c>PUB_KEY</c> (the publisher's) to <c>api.acme.test</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AppPackSecretTests(TevrinApiFactory factory)
{
    private const string Value = "crm-live-0123456789wxyz";

    private static readonly string[] AcmeHosts = ["api.acme.test"];

    private static readonly string[] OtherHosts = ["api.acme.test", "evil.test"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string IdOnly => "id";

    /// <summary>A published public pack whose tool uses a consumer secret and a publisher secret.</summary>
    private Task<(ProjectFixture Fixture, string Slug)> PublishedWithSecretsAsync() => PublishedAsync(factory, build: async fixture =>
    {
        var path = UserPackApi.PackPath(fixture);
        await ProjectApi.ReadAsync<PackToolDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{path}/tools", new
            {
                key = "lookup",
                title = "Lookup",
                description = "Looks up a customer.",
                inputSchema = new { type = "object", properties = new { id = new { type = "string" } }, required = new[] { IdOnly } },
                method = "GET",
                url = "https://api.acme.test/customers/{id}",
                headers = new Dictionary<string, string> { ["Authorization"] = "Bearer {{secret.CRM_TOKEN}}", ["X-Key"] = "{{secret.PUB_KEY}}" },
            }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackSecretDto>(await fixture.Owner.Client.PatchAsJsonAsync(
            $"{path}/secrets/CRM_TOKEN", new { description = "Your CRM token", providedBy = "consumer" }, Ct));
        await ProjectApi.ReadAsync<PackSecretDto>(await fixture.Owner.Client.PutAsJsonAsync(
            $"{path}/secrets/PUB_KEY", new { value = "publisher-key-1111", description = "Ours" }, Ct));
    });

    private async Task<(ProjectFixture Fixture, string Slug, ApiSession Owner, CreatedDeveloperAppDto App)> GrantedAsync()
    {
        var (fixture, slug) = await PublishedWithSecretsAsync();
        var owner = await ApiSession.RegisterAsync(factory);
        var app = await CreateAppAsync(owner);
        await GrantAsync(owner, app.App.Id, slug);
        return (fixture, slug, owner, app);
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, Guid appId, string slug, string name, object body) =>
        client.PutAsJsonAsync($"{Secrets(appId, slug)}/{name}", body, Ct);

    [Fact]
    public async Task FR523_the_owner_sees_the_consumer_secrets_sets_one_and_sees_only_its_last_4()
    {
        var (fixture, slug, owner, app) = await GrantedAsync();
        using var session = owner;

        var before = await ProjectApi.ReadAsync<List<AppPackSecretDto>>(await owner.Client.GetAsync(Secrets(app.App.Id, slug), Ct));
        var listed = Assert.Single(before);
        Assert.Equal(("CRM_TOKEN", "Your CRM token", PackSecretProvider.Consumer, ConsumerSecretState.NotSet), (listed.Name, listed.Description, listed.ProvidedBy, listed.State));
        Assert.Equal(AcmeHosts, listed.Hosts);
        Assert.Null(listed.Last4);

        using var put = await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = AcmeHosts });
        var putJson = await put.Content.ReadAsStringAsync(Ct);
        var set = await ProjectApi.ReadAsync<AppPackSecretDto>(put);
        Assert.Equal((ConsumerSecretState.Set, "wxyz"), (set.State, set.Last4));
        Assert.Equal(AcmeHosts, set.ConfirmedHosts);
        Assert.DoesNotContain(Value, putJson, StringComparison.Ordinal);

        var listJson = await owner.Client.GetStringAsync(new Uri(Secrets(app.App.Id, slug), UriKind.Relative), Ct);
        Assert.DoesNotContain(Value, listJson, StringComparison.Ordinal);
        Assert.Contains("\"set\"", listJson, StringComparison.Ordinal);
        var stored = await ProjectApi.WithDbAsync(factory, db => db.AppPackSecrets.AsNoTracking().SingleAsync(s => s.AppId == app.App.Id, Ct));
        Assert.DoesNotContain(Value, stored.ValueEncrypted, StringComparison.Ordinal);

        // The publisher's Publish page shows nothing about it.
        var publisherJson = await fixture.Owner.Client.GetStringAsync(new Uri(PackAccess(fixture), UriKind.Relative), Ct);
        Assert.DoesNotContain("wxyz", publisherJson, StringComparison.Ordinal);
        Assert.DoesNotContain("CRM_TOKEN", publisherJson, StringComparison.Ordinal);

        var events = (await ProjectApi.WithDbAsync(factory, db => db.Events.AsNoTracking().Where(e => e.Type == EventTypes.AppPackSecretChanged).ToListAsync(Ct)))
            .Where(e => e.Payload.Contains(app.App.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Contains("\"value_set\"", Assert.Single(events).Payload, StringComparison.Ordinal);
        Assert.DoesNotContain(Value, events[0].Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR523_hosts_must_be_the_ones_listed_a_publisher_secret_is_VALIDATION_and_an_unknown_one_404()
    {
        var (_, slug, owner, app) = await GrantedAsync();
        using var session = owner;

        await Problems.AssertAsync(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = OtherHosts }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { confirmHosts = AcmeHosts }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { value = "line\nbreak", confirmHosts = AcmeHosts }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await PutAsync(owner.Client, app.App.Id, slug, "PUB_KEY", new { value = Value, confirmHosts = AcmeHosts }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await owner.Client.DeleteAsync($"{Secrets(app.App.Id, slug)}/PUB_KEY", Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await PutAsync(owner.Client, app.App.Id, slug, "NOPE", new { value = Value, confirmHosts = AcmeHosts }), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await owner.Client.GetAsync(Secrets(app.App.Id, "careers"), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.False(await ProjectApi.WithDbAsync(factory, db => db.AppPackSecrets.AnyAsync(s => s.AppId == app.App.Id, Ct)));

        // Confirming without a new value works once a value is stored.
        await ProjectApi.ReadAsync<AppPackSecretDto>(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = AcmeHosts }));
        var confirmed = await ProjectApi.ReadAsync<AppPackSecretDto>(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { confirmHosts = AcmeHosts }));
        Assert.Equal((ConsumerSecretState.Set, "wxyz"), (confirmed.State, confirmed.Last4));
    }

    [Fact]
    public async Task FR523_a_PAT_gets_403_another_user_404_and_nothing_is_stored()
    {
        var (_, slug, owner, app) = await GrantedAsync();
        using var session = owner;
        using var pat = ApiSession.BearerClient(factory, await PatAsync(owner));
        using var other = await ApiSession.RegisterAsync(factory);

        await Problems.AssertAsync(await pat.GetAsync(new Uri(Secrets(app.App.Id, slug), UriKind.Relative), Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await PutAsync(pat, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = AcmeHosts }), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await pat.DeleteAsync(new Uri($"{Secrets(app.App.Id, slug)}/CRM_TOKEN", UriKind.Relative), Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await PutAsync(other.Client, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = AcmeHosts }), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.False(await ProjectApi.WithDbAsync(factory, db => db.AppPackSecrets.AnyAsync(s => s.AppId == app.App.Id, Ct)));

        // The access list itself takes a PAT (only the secrets need a browser session).
        Assert.Equal(HttpStatusCode.OK, (await pat.GetAsync(new Uri(Access(app.App.Id), UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR523_values_survive_removing_access_are_removed_by_the_owner_and_go_with_the_app()
    {
        var (_, slug, owner, app) = await GrantedAsync();
        using var session = owner;
        await ProjectApi.ReadAsync<AppPackSecretDto>(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = AcmeHosts }));

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"{Access(app.App.Id)}/{slug}", Ct)).StatusCode);
        var kept = Assert.Single(await ProjectApi.ReadAsync<List<AppPackSecretDto>>(await owner.Client.GetAsync(Secrets(app.App.Id, slug), Ct)));
        Assert.Equal(ConsumerSecretState.Set, kept.State);
        await GrantAsync(owner, app.App.Id, slug);
        Assert.Equal(ConsumerSecretState.Set, Assert.Single(await ProjectApi.ReadAsync<List<AppPackSecretDto>>(await owner.Client.GetAsync(Secrets(app.App.Id, slug), Ct))).State);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"{Secrets(app.App.Id, slug)}/CRM_TOKEN", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"{Secrets(app.App.Id, slug)}/CRM_TOKEN", Ct)).StatusCode);
        Assert.Equal(ConsumerSecretState.NotSet, Assert.Single(await ProjectApi.ReadAsync<List<AppPackSecretDto>>(await owner.Client.GetAsync(Secrets(app.App.Id, slug), Ct))).State);

        await ProjectApi.ReadAsync<AppPackSecretDto>(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = AcmeHosts }));
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Client.DeleteAsync($"/api/apps/{app.App.Id}", Ct)).StatusCode);
        Assert.False(await ProjectApi.WithDbAsync(factory, db => db.AppPackSecrets.AnyAsync(s => s.AppId == app.App.Id, Ct)));
    }

    [Fact]
    public async Task FR523_a_new_version_sending_the_secret_to_another_host_needs_confirming()
    {
        var (fixture, slug, owner, app) = await GrantedAsync();
        using var session = owner;
        await ProjectApi.ReadAsync<AppPackSecretDto>(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { value = Value, confirmHosts = AcmeHosts }));

        // 1.1.0 adds a tool that sends CRM_TOKEN to hooks.acme.test.
        await ProjectApi.ReadAsync<PackToolDto>(
            await fixture.Contributor.Client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/tools", new
            {
                key = "hook",
                title = "Hook",
                description = "Posts a hook.",
                inputSchema = new { type = "object" },
                method = "GET",
                url = "https://hooks.acme.test/ping",
                headers = new Dictionary<string, string> { ["Authorization"] = "Bearer {{secret.CRM_TOKEN}}" },
            }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PackVersionDto>(
            await fixture.Owner.Client.PostAsJsonAsync($"{UserPackApi.PackPath(fixture)}/versions", new { version = "1.1.0", notes = "Hooks" }, Ct), HttpStatusCode.Created);

        var secret = Assert.Single(await ProjectApi.ReadAsync<List<AppPackSecretDto>>(await owner.Client.GetAsync(Secrets(app.App.Id, slug), Ct)));
        Assert.Equal(ConsumerSecretState.NeedsConfirming, secret.State);
        Assert.Equal(["api.acme.test", "hooks.acme.test"], secret.Hosts);

        var confirmed = await ProjectApi.ReadAsync<AppPackSecretDto>(await PutAsync(owner.Client, app.App.Id, slug, "CRM_TOKEN", new { confirmHosts = secret.Hosts }));
        Assert.Equal(ConsumerSecretState.Set, confirmed.State);
    }
}
