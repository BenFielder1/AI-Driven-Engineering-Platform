using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Access;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-533 (1.0.0, M108): accounts on the auth host's pages: the same answer for a wrong password and an unknown email,
/// lockout, the per-IP sign-in limit, the first account becoming Admin, and the registration page's refusals. Split from
/// <see cref="WebSignInTests"/> by responsibility (FR-436).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WebSignInAccountTests(TevrinApiFactory api) : IAsyncLifetime
{
    private TevrinAuthFactory _auth = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _auth.DisposeAsync();

    private async Task<(AppUser User, string Password)> CreateUserAsync(TevrinAuthFactory? auth = null)
    {
        await using var scope = (auth ?? _auth).Services.CreateAsyncScope();
        var email = $"web-{Guid.NewGuid():N}@tevrin.test";
        var user = new AppUser { Email = email, UserName = email, Name = "Web User" };
        var result = await scope.ServiceProvider.GetRequiredService<TevrinAccounts>().CreateAsync(user, TevrinApiFactory.Password, Ct);
        Assert.True(result.Succeeded);
        return (user, TevrinApiFactory.Password);
    }

    // ---- FR-533: wrong passwords, lockout, registration ----

    [Fact]
    public async Task FR533_a_wrong_password_and_an_unknown_email_get_the_same_answer()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, _) = await CreateUserAsync();

        using var wrong = await browser.SignInAsync(user.Email!, "Wrong-passw0rd");
        using var unknown = await browser.SignInAsync($"nobody-{Guid.NewGuid():N}@tevrin.test", "Wrong-passw0rd");

        foreach (var response in new[] { wrong, unknown })
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var html = await response.Content.ReadAsStringAsync(Ct);
            Assert.Contains("Email or password is incorrect.", html, StringComparison.Ordinal);
            Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("Wrong-passw0rd", html, StringComparison.Ordinal);
        }

        Assert.Null(browser.IdpCookie);
    }

    [Fact]
    public async Task FR533_ten_wrong_passwords_lock_the_account_for_5_minutes()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, password) = await CreateUserAsync();
        var token = await browser.FormTokenAsync("/account/signin");

        for (var i = 0; i < 10; i++)
        {
            using var wrong = await browser.PostFormAsync("/account/signin", new Dictionary<string, string> { ["Email"] = user.Email!, ["Password"] = "Wrong-passw0rd" }, token);
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        using var right = await browser.PostFormAsync("/account/signin", new Dictionary<string, string> { ["Email"] = user.Email!, ["Password"] = password }, token);

        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Contains("Too many attempts. Try again in 5 minutes.", await right.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Null(browser.IdpCookie);
    }

    [Fact]
    public async Task FR533_more_than_5_sign_in_posts_a_minute_from_one_ip_get_429()
    {
        await using var limited = _auth.WithWebHostBuilder(b => b.UseSetting("Auth:RateLimits:SignInPerIpPerMinute", "5"));
        using var browser = new AuthBrowser(limited);
        var token = await browser.FormTokenAsync("/account/signin");

        HttpStatusCode last = default;
        var html = string.Empty;
        for (var i = 0; i < 6; i++)
        {
            using var response = await browser.PostFormAsync("/account/signin", new Dictionary<string, string> { ["Email"] = "a@tevrin.test", ["Password"] = "x" }, token);
            last = response.StatusCode;
            html = await response.Content.ReadAsStringAsync(Ct);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
        Assert.Contains("Too many requests. Wait a minute and try again.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR533_registration_on_a_new_database_makes_the_first_account_Admin_and_the_second_User()
    {
        var connectionString = await api.CreateMigratedDatabaseAsync(Ct);
        await using var fresh = new TevrinAuthFactory(connectionString);
        using var first = new AuthBrowser(fresh);
        using var second = new AuthBrowser(fresh);
        var (verifier, challenge) = AuthBrowser.Pkce();
        var authorize = AuthBrowser.AuthorizeUrl(challenge);

        using var registered = await first.RegisterAsync("first@tevrin.test", "First", "Passw0rd-first", authorize);
        using var other = await second.RegisterAsync("second@tevrin.test", "Second", "Passw0rd-second");

        Assert.Equal(HttpStatusCode.Found, registered.StatusCode);
        Assert.Equal(authorize, registered.Headers.Location!.OriginalString);
        Assert.NotNull(first.IdpCookie);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Contains("You're signed in.", WebUtility.HtmlDecode(await other.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);

        await using var scope = fresh.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        Assert.Equal(SystemRole.Admin, (await users.FindByEmailAsync("first@tevrin.test"))!.SystemRole);
        Assert.Equal(SystemRole.User, (await users.FindByEmailAsync("second@tevrin.test"))!.SystemRole);

        var (code, _) = await first.CodeAsync(authorize);
        Assert.Equal(HttpStatusCode.OK, (await first.ExchangeAsync(code, verifier)).Status);
    }

    [Fact]
    public async Task FR533_registration_refuses_a_taken_email_and_a_weak_password_in_the_page()
    {
        using var browser = new AuthBrowser(_auth);
        var (user, _) = await CreateUserAsync();

        using var taken = await browser.RegisterAsync(user.Email!, "Someone", "Passw0rd-other");
        using var weak = await browser.RegisterAsync($"weak-{Guid.NewGuid():N}@tevrin.test", "Someone", "password");

        var takenHtml = WebUtility.HtmlDecode(await taken.Content.ReadAsStringAsync(Ct));
        Assert.Contains("An account with this email already exists.", takenHtml, StringComparison.Ordinal);
        Assert.Contains("Sign in instead.", takenHtml, StringComparison.Ordinal);
        var weakHtml = await weak.Content.ReadAsStringAsync(Ct);
        Assert.Contains("id=\"password-error\"", weakHtml, StringComparison.Ordinal);
        Assert.Contains("aria-describedby=\"password-hint password-error\"", weakHtml, StringComparison.Ordinal);
        Assert.Null(browser.IdpCookie);
    }
}
