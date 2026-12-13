using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Auth;
using Tevrin.Domain.Access;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Accounts;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-539 (1.0.0, M110): the web sign-in flow of §4.123 end to end, with <c>api</c> and <c>auth</c> on one database and a
/// <see cref="CrossHostBrowser"/> that keeps cookies and follows redirects across both: registration through
/// <c>prompt=create</c>, sign-in and sign-out, a returning session with no form, <c>prompt=create</c> with a live session,
/// a wrong password and lockout, a tampered <c>state</c> and a replayed callback, and the first account becoming Admin.
/// The code exchange's refusals are in <see cref="WebSignInCodeTests"/>, the tickets of §4.125 in
/// <see cref="SignInTicketFlowTests"/>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WebSignInFlowTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;
    private WebApplicationFactory<Program> _web = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        _web = CrossHostBrowser.WebClientOf(api, _auth);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _web.DisposeAsync();
        await _auth.DisposeAsync();
    }

    private CrossHostBrowser Browser() => new(_web, _auth);

    private static string NewEmail() => $"flow-{Guid.NewGuid():N}@tevrin.test";

    private async Task<AppUser> CreateUserAsync()
    {
        await using var scope = _auth.Services.CreateAsyncScope();
        var email = NewEmail();
        var user = new AppUser { Email = email, UserName = email, Name = "Flow User" };
        Assert.True((await scope.ServiceProvider.GetRequiredService<TevrinAccounts>().CreateAsync(user, TevrinApiFactory.Password, Ct)).Succeeded);
        return user;
    }

    private static Dictionary<string, string> Credentials(string email, string password) =>
        new() { ["Email"] = email, ["Password"] = password };

    /// <summary>The web app's <c>/login?returnUrl=…</c> hop: <c>/api/auth/signin</c>, which lands on the Sign in page.</summary>
    private static async Task<Landing> SignInPageAsync(CrossHostBrowser browser, string returnUrl = "/home")
    {
        var page = await browser.GoAsync("/api/auth/signin?returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.True(page.IsAuthPage("/account/signin"), $"Expected the Sign in page, got {page.Url}");
        Assert.Equal(HttpStatusCode.OK, page.Status);
        return page;
    }

    private static async Task<Landing> SignInAsync(CrossHostBrowser browser, AppUser user, string returnUrl = "/home")
    {
        var landed = await browser.SubmitAsync(await SignInPageAsync(browser, returnUrl), Credentials(user.Email!, TevrinApiFactory.Password));
        Assert.True(landed.IsWebPage(returnUrl), $"Expected {returnUrl}, got {landed.Url} after {string.Join(" → ", landed.Visited)}");
        return landed;
    }

    private static bool IsCallback(Uri uri) => uri.AbsolutePath == WebSignInRules.CallbackPath;

    // ---- registration, sign-in and sign-out ----

    [Fact]
    public async Task FR539_registration_through_prompt_create_ends_on_the_return_url_with_tevrin_auth_and_me()
    {
        using var browser = Browser();
        var email = NewEmail();

        var form = await browser.GoAsync("/api/auth/signin?prompt=create&returnUrl=" + Uri.EscapeDataString("/build/42?tab=gates"));
        Assert.True(form.IsAuthPage("/account/register"), form.Url.ToString());
        Assert.Contains("Create your Tevrin account", form.Text, StringComparison.Ordinal);

        var landed = await browser.SubmitAsync(form, new Dictionary<string, string> { ["Email"] = email, ["Name"] = "New Person", ["Password"] = "Passw0rd-new" });

        Assert.True(landed.IsWebPage("/build/42?tab=gates"), landed.Url.ToString());
        Assert.NotNull(browser.WebCookie("tevrin.auth"));
        Assert.NotNull(browser.AuthCookie("tevrin.idp"));
        // §8: the password is typed only on auth; nothing on the web origin received a form.
        Assert.DoesNotContain(landed.Visited, u => u.Host == CrossHostBrowser.WebOrigin.Host && u.AbsolutePath.StartsWith("/account", StringComparison.Ordinal));
        var (status, me) = await browser.MeAsync();
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((email, "New Person"), (me!.Email, me.Name));
    }

    [Fact]
    public async Task FR539_sign_in_then_sign_out_clears_both_sessions_and_ends_on_the_web_home()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, user, "/build");
        Assert.Equal(user.Id, (await browser.MeAsync()).User!.Id);

        var (status, endSessionUrl) = await browser.LogoutAsync();

        Assert.Equal(HttpStatusCode.OK, status);
        var endSession = new Uri(endSessionUrl!);
        Assert.Equal(TevrinAuthFactory.Issuer + "connect/endsession", endSession.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(endSession.Query);
        Assert.Equal((TevrinAuthFactory.WebClientId, TevrinAuthFactory.WebPostLogout), (query["client_id"].ToString(), query["post_logout_redirect_uri"].ToString()));
        Assert.Null(browser.WebCookie("tevrin.auth"));
        Assert.NotNull(browser.AuthCookie("tevrin.idp"));

        var after = await browser.GoAsync(endSessionUrl!);

        Assert.True(after.IsWebPage("/"), after.Url.ToString());
        Assert.False(after.ShowedAccountPage("/account/signedout"));
        Assert.Null(browser.AuthCookie("tevrin.idp"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.MeAsync()).Status);
        // Opening the app again shows the Sign in form.
        await SignInPageAsync(browser);
    }

    [Fact]
    public async Task FR539_logout_without_the_XSRF_header_is_refused_and_keeps_the_session()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, user);
        browser.WebCookie("XSRF-TOKEN")!.Expired = true;

        var (status, endSessionUrl) = await browser.LogoutAsync();

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Null(endSessionUrl);
        Assert.Equal(HttpStatusCode.OK, (await browser.MeAsync()).Status);
    }

    // ---- a returning session, and prompt=create with a session ----

    [Fact]
    public async Task FR539_with_only_tevrin_idp_left_sign_in_completes_with_no_form()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, user);
        browser.WebCookie("tevrin.auth")!.Expired = true;
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.MeAsync()).Status);
        Assert.NotNull(browser.AuthCookie("tevrin.idp"));

        var landed = await browser.GoAsync("/api/auth/signin?returnUrl=%2Fbuild");

        Assert.True(landed.IsWebPage("/build"), landed.Url.ToString());
        Assert.False(landed.ShowedAccountPage("/account/signin"));
        Assert.Contains(landed.Visited, IsCallback);
        Assert.Equal(user.Id, (await browser.MeAsync()).User!.Id);
    }

    [Fact]
    public async Task FR539_prompt_create_with_a_live_session_signs_in_with_no_second_account()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();
        await SignInAsync(browser, user);
        browser.WebCookie("tevrin.auth")!.Expired = true;
        var before = await ProjectApi.WithDbAsync(_web, db => db.Users.CountAsync(Ct));

        var landed = await browser.GoAsync("/api/auth/signin?prompt=create&returnUrl=%2Fhome");

        Assert.True(landed.IsWebPage("/home"), landed.Url.ToString());
        Assert.False(landed.ShowedAccountPage("/account/register"));
        Assert.Equal(user.Id, (await browser.MeAsync()).User!.Id);
        Assert.Equal(before, await ProjectApi.WithDbAsync(_web, db => db.Users.CountAsync(Ct)));
    }

    // ---- a wrong password, and lockout ----

    [Fact]
    public async Task FR539_a_wrong_password_stays_on_the_sign_in_page_and_signs_nobody_in()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();

        var page = await browser.SubmitAsync(await SignInPageAsync(browser), Credentials(user.Email!, "Wrong-passw0rd"));

        Assert.True(page.IsAuthPage("/account/signin"), page.Url.ToString());
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("Email or password is incorrect.", page.Text, StringComparison.Ordinal);
        Assert.Null(browser.AuthCookie("tevrin.idp"));
        Assert.Null(browser.WebCookie("tevrin.auth"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.MeAsync()).Status);

        // The same form still works with the right password and returns to the page.
        var landed = await browser.SubmitAsync(page, Credentials(user.Email!, TevrinApiFactory.Password));
        Assert.True(landed.IsWebPage("/home"), landed.Url.ToString());
    }

    [Fact]
    public async Task FR539_ten_wrong_passwords_lock_the_account_and_the_right_one_then_fails()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();
        var page = await SignInPageAsync(browser);

        for (var i = 0; i < 10; i++)
        {
            page = await browser.SubmitAsync(page, Credentials(user.Email!, "Wrong-passw0rd"));
            Assert.True(page.IsAuthPage("/account/signin"), page.Url.ToString());
        }

        page = await browser.SubmitAsync(page, Credentials(user.Email!, TevrinApiFactory.Password));

        Assert.True(page.IsAuthPage("/account/signin"), page.Url.ToString());
        Assert.Contains("Too many attempts. Try again in 5 minutes.", page.Text, StringComparison.Ordinal);
        Assert.Null(browser.AuthCookie("tevrin.idp"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.MeAsync()).Status);
        await using var scope = _auth.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByIdAsync(user.Id.ToString());
        Assert.True(stored!.LockoutEnd > DateTimeOffset.UtcNow.AddMinutes(4));
    }

    // ---- a tampered state and a replayed callback, through api ----

    [Fact]
    public async Task FR539_a_tampered_state_on_the_real_callback_goes_to_SIGN_IN_FAILED()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();
        var callback = await browser.SubmitAsync(await SignInPageAsync(browser), Credentials(user.Email!, TevrinApiFactory.Password), IsCallback);
        Assert.True(IsCallback(callback.Url), callback.Url.ToString());
        var query = QueryHelpers.ParseQuery(callback.Url.Query);

        var tampered = QueryHelpers.AddQueryString(WebSignInRules.CallbackPath, new Dictionary<string, string?>
        {
            ["code"] = query["code"].ToString(),
            ["state"] = query["state"].ToString()[..^4] + "AAAA",
        });
        var landed = await browser.GoAsync(tampered);

        Assert.True(landed.IsWebPage(WebSignInRules.FailureUrl), landed.Url.ToString());
        Assert.Null(browser.WebCookie("tevrin.auth"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.MeAsync()).Status);
    }

    [Fact]
    public async Task FR539_a_callback_replayed_with_a_used_code_goes_to_SIGN_IN_FAILED()
    {
        var user = await CreateUserAsync();
        using var browser = Browser();
        var callback = await browser.SubmitAsync(await SignInPageAsync(browser), Credentials(user.Email!, TevrinApiFactory.Password), IsCallback);
        Assert.True((await browser.GoAsync(callback.Url.AbsoluteUri)).IsWebPage("/home"));

        // A second browser that replays the same callback URL (code and state) gets nothing.
        using var replay = Browser();
        var replayed = await replay.GoAsync(callback.Url.AbsoluteUri);
        // The first browser replaying it: its correlation cookie is spent, and the code with it.
        var again = await browser.GoAsync(callback.Url.AbsoluteUri);

        Assert.True(replayed.IsWebPage(WebSignInRules.FailureUrl), replayed.Url.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.MeAsync()).Status);
        Assert.True(again.IsWebPage(WebSignInRules.FailureUrl), again.Url.ToString());
    }

    // ---- the first account becomes Admin ----

    [Fact]
    public async Task FR539_on_a_new_database_the_first_account_registered_through_the_flow_is_Admin_and_the_second_User()
    {
        var connectionString = await api.CreateMigratedDatabaseAsync(Ct);
        await using var auth = new TevrinAuthFactory(connectionString);
        await using var web = CrossHostBrowser.WebClientOf(api, auth, connectionString);
        using var first = new CrossHostBrowser(web, auth);
        using var second = new CrossHostBrowser(web, auth);

        foreach (var (browser, email) in new[] { (first, "first@tevrin.test"), (second, "second@tevrin.test") })
        {
            var form = await browser.GoAsync("/api/auth/signin?prompt=create&returnUrl=%2Fhome");
            Assert.True(form.IsAuthPage("/account/register"), form.Url.ToString());
            var landed = await browser.SubmitAsync(form, new Dictionary<string, string> { ["Email"] = email, ["Name"] = "Person", ["Password"] = "Passw0rd-fresh" });
            Assert.True(landed.IsWebPage("/home"), landed.Url.ToString());
        }

        Assert.Equal(SystemRole.Admin, (await first.MeAsync()).User!.SystemRole);
        Assert.Equal(SystemRole.User, (await second.MeAsync()).User!.SystemRole);
    }
}
