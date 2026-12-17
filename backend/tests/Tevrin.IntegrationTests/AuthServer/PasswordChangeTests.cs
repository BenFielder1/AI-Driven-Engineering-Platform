using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.EntityFrameworkCore.Models;
using Tevrin.Api.Features.Auth;
using Tevrin.Auth.Pages.Account;
using Tevrin.Domain.Common;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;
using Tevrin.Platform.Packs;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-588 (1.1.0, M122), D-1.1.0-21: <c>/account/password</c> on the auth host. A recent sign-in changes the password;
/// every other session of the account then gets 401 on its next request and its refresh tokens are revoked; the audit
/// event and the notice job are written. A sign-in older than 10 minutes is sent to sign in again and comes back; a
/// Git-host account sets a first password; a wrong current password and a missing antiforgery token change nothing.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class PasswordChangeTests(TevrinApiFactory api) : IAsyncLifetime
{
    private const string NewPassword = "N3w-passw0rd-for-tests";
    private const string Page = "/account/password";

    private TevrinAuthFactory _auth = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _auth.DisposeAsync();

    [Fact]
    public async Task FR588_acceptance_changing_the_password_ends_the_other_session()
    {
        using var first = await ApiSession.RegisterAsync(api);
        using var second = await ApiSession.LoginAsync(api, first.User!.Email);
        Assert.Equal(HttpStatusCode.OK, (await second.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct)).StatusCode);
        var refresh = await AddRefreshTokenAsync(first.User.Id);
        using var browser = await SignedInBrowserAsync(first.User.Email);

        var html = await ChangeAsync(browser, TevrinApiFactory.Password);

        Assert.Contains(PasswordModel.ChangedMessage, html, StringComparison.Ordinal);
        Assert.DoesNotContain(NewPassword, html, StringComparison.Ordinal);
        Assert.DoesNotContain(TevrinApiFactory.Password, html, StringComparison.Ordinal);
        await Problems.AssertAsync(await second.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        await Problems.AssertAsync(await first.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        Assert.Equal(OpenIddict.Abstractions.OpenIddictConstants.Statuses.Revoked, await TokenStatusAsync(refresh));

        // This browser's own auth session is kept, and the new password works.
        using (var again = await browser.GetAsync(Page))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        }

        await using var scope = _auth.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = (await users.FindByIdAsync(first.User.Id.ToString()))!;
        Assert.True(await users.CheckPasswordAsync(user, NewPassword));
        Assert.False(await users.CheckPasswordAsync(user, TevrinApiFactory.Password));
    }

    [Fact]
    public async Task FR588_the_change_is_audited_and_the_notice_is_queued()
    {
        using var session = await ApiSession.RegisterAsync(api);
        var userId = session.User!.Id;
        using var browser = await SignedInBrowserAsync(session.User.Email);

        Assert.Contains(PasswordModel.ChangedMessage, await ChangeAsync(browser, TevrinApiFactory.Password), StringComparison.Ordinal);

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TevrinDbContext>();
        var audit = await db.Events.AsNoTracking().SingleAsync(e => e.Type == EventTypes.PasswordChanged && e.Actor == userId.ToString(), Ct);
        Assert.Null(audit.ProjectId);
        Assert.Contains("\"method\": \"changed\"", audit.Payload.Replace("\":\"", "\": \"", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain(NewPassword, audit.Payload, StringComparison.Ordinal);
        var notices = await db.Jobs.AsNoTracking().Where(j => j.Type == PlatformJobTypes.PasswordChangedNotice).Select(j => j.Payload).ToListAsync(Ct);
        Assert.Single(notices, p => p.Contains(userId.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR588_acceptance_a_sign_in_older_than_10_minutes_signs_in_again_and_comes_back()
    {
        using var session = await ApiSession.RegisterAsync(api);
        using var browser = await SignedInBrowserAsync(session.User!.Email);
        await using var later = _auth.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(new ShiftedClock(PasswordChangeRules.RecentSignIn + TimeSpan.FromMinutes(1)))));
        using var sameBrowserLater = new AuthBrowser(later, browser.Cookies);

        using var get = await sameBrowserLater.GetAsync(Page);
        using var post = await sameBrowserLater.Client.PostAsync(new Uri(Page, UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["CurrentPassword"] = TevrinApiFactory.Password,
            ["NewPassword"] = NewPassword,
            ["ConfirmPassword"] = NewPassword,
        }), Ct);

        Assert.Equal(HttpStatusCode.Found, get.StatusCode);
        Assert.Equal(PasswordChangeRules.SignInAgainUrl(), get.Headers.Location!.OriginalString);
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
        await using (var scope = _auth.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            Assert.True(await users.CheckPasswordAsync((await users.FindByIdAsync(session.User.Id.ToString()))!, TevrinApiFactory.Password));
        }

        // Signing in again (with the later clock) goes back to the page, which now opens.
        using var signIn = await sameBrowserLater.SignInAsync(session.User.Email, TevrinApiFactory.Password, Page);
        Assert.Equal(HttpStatusCode.Found, signIn.StatusCode);
        Assert.Equal(Page, signIn.Headers.Location!.OriginalString);
        using var opened = await sameBrowserLater.GetAsync(Page);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
    }

    [Fact]
    public async Task FR588_signing_in_for_the_password_page_says_why()
    {
        using var browser = new AuthBrowser(_auth);

        using var response = await browser.GetAsync(PasswordChangeRules.SignInAgainUrl());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("To change your password, sign in again.", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR588_without_a_session_the_page_sends_to_sign_in()
    {
        using var browser = new AuthBrowser(_auth);

        using var response = await browser.GetAsync(Page);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(PasswordChangeRules.SignInAgainUrl(), response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task FR588_a_git_host_account_sets_a_first_password()
    {
        using var session = await ApiSession.RegisterAsync(api);
        using var browser = await SignedInBrowserAsync(session.User!.Email);
        // As if the account had only ever signed in with a Git host: no password, the same security stamp.
        await ProjectApi.WithDbAsync(api, db => db.Users.Where(u => u.Id == session.User.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.PasswordHash, (string?)null), Ct));

        using var get = await browser.GetAsync(Page);
        var form = await get.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.DoesNotContain("name=\"CurrentPassword\"", form, StringComparison.Ordinal);

        var html = await ChangeAsync(browser, currentPassword: null);

        Assert.Contains(PasswordModel.SetMessage, html, StringComparison.Ordinal);
        Assert.True((await FindUserAsync(session.User.Id))!.PasswordHash is not null);
        await Problems.AssertAsync(await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        var me = await ApiSession.LoginAsync(api, session.User.Email);
        Assert.True(me.User!.HasPassword);
        me.Dispose();
    }

    [Fact]
    public async Task FR588_a_wrong_current_password_changes_nothing()
    {
        using var session = await ApiSession.RegisterAsync(api);
        using var browser = await SignedInBrowserAsync(session.User!.Email);

        var html = await ChangeAsync(browser, "Wr0ng-current-password");

        Assert.Contains(PasswordChanges.WrongCurrentPassword, System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal);
        Assert.DoesNotContain(PasswordModel.ChangedMessage, html, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(1, (await FindUserAsync(session.User.Id))!.AccessFailedCount);
    }

    [Fact]
    public async Task FR588_new_passwords_that_differ_or_fail_the_rules_change_nothing()
    {
        using var session = await ApiSession.RegisterAsync(api);
        using var browser = await SignedInBrowserAsync(session.User!.Email);

        using var mismatch = await browser.PostFormAsync(Page, Fields(TevrinApiFactory.Password, NewPassword, NewPassword + "x"));
        using var weak = await browser.PostFormAsync(Page, Fields(TevrinApiFactory.Password, "short", "short"));

        Assert.Contains(PasswordModel.Mismatch, System.Net.WebUtility.HtmlDecode(await mismatch.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
        Assert.DoesNotContain(PasswordModel.ChangedMessage, await weak.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR588_a_post_without_the_antiforgery_token_is_400()
    {
        using var session = await ApiSession.RegisterAsync(api);
        using var browser = await SignedInBrowserAsync(session.User!.Email);

        using var response = await browser.PostFormAsync(Page, Fields(TevrinApiFactory.Password, NewPassword, NewPassword), token: string.Empty);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await session.Client.GetAsync(new Uri("/api/auth/me", UriKind.Relative), Ct)).StatusCode);
    }

    [Fact]
    public async Task FR588_the_page_has_the_auth_pages_security_headers()
    {
        using var session = await ApiSession.RegisterAsync(api);
        using var browser = await SignedInBrowserAsync(session.User!.Email);

        using var response = await browser.GetAsync(Page);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("frame-ancestors 'none'", string.Join(' ', response.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        Assert.Equal("DENY", string.Join(' ', response.Headers.GetValues("X-Frame-Options")));
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR588_providers_link_to_the_password_page()
    {
        using var session = new ApiSession(api);

        var providers = await session.Client.GetFromJsonAsync<AuthProvidersDto>("/api/auth/providers", ApiSession.Json, Ct);

        Assert.EndsWith(Page, providers!.PasswordUrl, StringComparison.Ordinal);
    }

    private async Task<AuthBrowser> SignedInBrowserAsync(string email)
    {
        var browser = new AuthBrowser(_auth);
        using var signedIn = await browser.SignInAsync(email, TevrinApiFactory.Password, Page);
        Assert.Equal(HttpStatusCode.Found, signedIn.StatusCode);
        Assert.Equal(Page, signedIn.Headers.Location!.OriginalString);
        return browser;
    }

    private static Dictionary<string, string> Fields(string? current, string next, string confirm)
    {
        var fields = new Dictionary<string, string> { ["NewPassword"] = next, ["ConfirmPassword"] = confirm };
        if (current is not null)
        {
            fields["CurrentPassword"] = current;
        }

        return fields;
    }

    private static async Task<string> ChangeAsync(AuthBrowser browser, string? currentPassword)
    {
        using var response = await browser.PostFormAsync(Page, Fields(currentPassword, NewPassword, NewPassword));
        var html = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200, got {(int)response.StatusCode}: {html}");
        return html;
    }

    private Task<AppUser?> FindUserAsync(Guid userId) =>
        ProjectApi.WithDbAsync(api, db => db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, Ct));

    private Task<Guid> AddRefreshTokenAsync(Guid userId) =>
        ProjectApi.WithDbAsync(api, async db =>
        {
            var token = new OpenIddictEntityFrameworkCoreToken<Guid>
            {
                Subject = userId.ToString(),
                Status = OpenIddict.Abstractions.OpenIddictConstants.Statuses.Valid,
                Type = OpenIddict.Abstractions.OpenIddictConstants.TokenTypeHints.RefreshToken,
                CreationDate = DateTime.UtcNow,
                ExpirationDate = DateTime.UtcNow.AddDays(1),
            };
            db.Add(token);
            await db.SaveChangesAsync(Ct);
            return token.Id;
        });

    private Task<string?> TokenStatusAsync(Guid tokenId) =>
        ProjectApi.WithDbAsync(api, db => db.Set<OpenIddictEntityFrameworkCoreToken<Guid>>().AsNoTracking()
            .Where(t => t.Id == tokenId).Select(t => t.Status).SingleAsync(Ct));

    /// <summary>The system clock moved by <paramref name="offset"/> (the auth host's view of "now").</summary>
    private sealed class ShiftedClock(TimeSpan offset) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + offset;
    }
}
