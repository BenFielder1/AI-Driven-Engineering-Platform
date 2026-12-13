using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tevrin.Api.Auth;
using Tevrin.Domain.Entities;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-537, §4.125 (1.0.0, M109): <c>sign_in_providers</c> written by <c>api</c> (at start-up and after an admin changes a
/// Git host's sign-in settings) and read by the auth host's Sign in page; and the Link page's wrong-password count, which
/// is atomic and burns the ticket at the third.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class SignInProviderAndTicketStoreTests(TevrinApiFactory api)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<SignInProvider?> ProviderAsync(WebApplicationFactory<Program> app, string key) =>
        ProjectApi.WithDbAsync(app, db => db.SignInProviders.AsNoTracking().SingleOrDefaultAsync(p => p.Key == key, Ct));

    /// <summary>Waits for the start-up sync, which runs in the background.</summary>
    private static async Task<SignInProvider?> EventuallyAsync(WebApplicationFactory<Program> app, string key, bool enabled)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (true)
        {
            var provider = await ProviderAsync(app, key);
            if (provider?.Enabled == enabled || DateTimeOffset.UtcNow > deadline)
            {
                return provider;
            }

            await Task.Delay(200, Ct);
        }
    }

    [Fact]
    public async Task FR537_api_writes_the_providers_at_start_up_and_the_sign_in_page_shows_their_buttons()
    {
        var app = BitbucketHarness.App(api, new FakeGitHubApi(), configuredConsumer: true);
        _ = app.Services; // starts the host and its start-up sync

        var provider = await EventuallyAsync(app, SignInTicketRules.BitbucketIdp, enabled: true);

        Assert.NotNull(provider);
        Assert.Equal(("Bitbucket", "/api/auth/bitbucket/start?mode=signin", true), (provider.DisplayName, provider.StartPath, provider.Enabled));
        await using var auth = new TevrinAuthFactory(api.ConnectionString);
        using var browser = new AuthBrowser(auth);
        using var page = await browser.GetAsync("/account/signin");
        var html = await page.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Continue with Bitbucket", html, StringComparison.Ordinal);
        Assert.Contains("/account/external/start?provider=bitbucket", html, StringComparison.Ordinal);

        // The button sets the binding cookie and goes to api's start route with its hash.
        using var start = await browser.GetAsync("/account/external/start?provider=bitbucket");
        Assert.Equal(HttpStatusCode.Found, start.StatusCode);
        // The binding cookie is scoped to /account (§4.125), so read it for that path.
        var binding = Assert.Single(browser.Cookies.GetCookies(new Uri(AuthBrowser.BaseAddress, "/account/external")), c => c.Name == SignInTicketRules.BindingCookieName);
        Assert.True(binding.HttpOnly);
        Assert.EndsWith("/api/auth/bitbucket/start?mode=signin&idpBinding=" + SignInTicketRules.Hash(binding.Value), start.Headers.Location!.OriginalString, StringComparison.Ordinal);
        await app.DisposeAsync();
    }

    [Fact]
    public async Task FR537_an_admin_change_to_a_git_hosts_sign_in_settings_resyncs_the_providers()
    {
        var app = BitbucketHarness.App(api, new FakeGitHubApi());
        await BitbucketHarness.SetDatabaseConsumerAsync(app, null, null);
        using var admin = await ApiSession.AdminAsync(app);
        try
        {
            // The start-up sync runs in the background: let it finish first, so a read it made before the PUT can't
            // overwrite the PUT's sync afterwards.
            var startup = app.Services.GetServices<IHostedService>().OfType<SignInProviderStartupSync>().Single();
            await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(30), Ct);

            Assert.Equal(HttpStatusCode.OK, (await admin.Client.PutAsJsonAsync(
                "/api/admin/integrations/bitbucket", new { clientId = BitbucketHarness.ClientId, clientSecret = BitbucketHarness.ClientSecret }, Ct)).StatusCode);
            Assert.True((await ProviderAsync(app, SignInTicketRules.BitbucketIdp))?.Enabled);

            Assert.Equal(HttpStatusCode.NoContent, (await admin.Client.DeleteAsync(new Uri("/api/admin/integrations/bitbucket", UriKind.Relative), Ct)).StatusCode);
            Assert.False((await EventuallyAsync(app, SignInTicketRules.BitbucketIdp, enabled: false))?.Enabled ?? false);
        }
        finally
        {
            await BitbucketHarness.SetDatabaseConsumerAsync(app, null, null);
            await app.DisposeAsync();
        }
    }

    [Fact]
    public async Task FR537_row8_concurrent_wrong_passwords_are_counted_once_each_and_the_third_burns_the_ticket()
    {
        using var owner = await ApiSession.RegisterAsync(api);
        var ticket = await IdpTickets.CreateAsync(api, SignInTicketPurposes.Link, owner.User!.Id, SignInTicketRules.BitbucketIdp, "{uuid}", confirm: false);
        var id = (await IdpTickets.FindAsync(api, ticket)).Id;

        var counts = await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ =>
        {
            await using var scope = api.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<SignInTicketStore>().RecordWrongPasswordAsync(id, Ct);
        }));

        Assert.Equal([1, 2, 3], counts.OfType<int>().Order());
        Assert.Equal(2, counts.Count(c => c is null));
        Assert.Equal(
            [SignInTicketOutcome.WrongPassword, SignInTicketOutcome.WrongPassword, SignInTicketOutcome.TooManyPasswords, SignInTicketOutcome.AlreadyUsed, SignInTicketOutcome.AlreadyUsed],
            counts.OrderBy(c => c ?? int.MaxValue).Select(SignInTicketRules.WrongPasswordCounted));
        var stored = await IdpTickets.FindAsync(api, ticket);
        Assert.Equal(3, stored.PasswordAttempts);
        Assert.NotNull(stored.UsedAt);
    }
}
