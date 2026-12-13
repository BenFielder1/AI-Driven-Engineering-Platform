using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tevrin.Api.Auth;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.IntegrationTests.Support;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.IntegrationTests.AuthServer;

/// <summary>
/// FR-539, §4.125 (1.0.0, M110): every row of the sign-in ticket table through the real <c>/account/external</c> page,
/// with Bitbucket (a fake, no network) as the Git host: "Continue with Bitbucket" on <c>auth</c>'s Sign in page sets the
/// binding cookie, <c>api</c> runs the OAuth flow and hands back a ticket, and <c>auth</c> redeems it. Rows: <c>sign_in</c>;
/// already used; expired (the auth host's <see cref="TimeProvider"/> moved past the 60 seconds); a missing or different
/// binding cookie; unknown (and its per-IP limit); <c>link</c> with the right password and the link-complete hop; and
/// <c>link</c> with 3 wrong passwords.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class SignInTicketFlowTests(TevrinApiFactory api) : IAsyncLifetime
{
    private const string Ticket = "/account/external";

    private TevrinAuthFactory _auth = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _auth = new TevrinAuthFactory(api.ConnectionString);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _auth.DisposeAsync();

    /// <summary><c>api</c> as the web client of the auth host, with Bitbucket's consumer configured and its traffic sent to
    /// <paramref name="bitbucket"/>; waits for the start-up sync that offers Bitbucket on the Sign in page.</summary>
    private async Task<WebApplicationFactory<Program>> AppAsync(FakeGitHubApi bitbucket)
    {
        var app = BitbucketHarness.App(CrossHostBrowser.WebClientOf(api, _auth), bitbucket, configuredConsumer: true,
            settings: new Dictionary<string, string> { ["App:PublicBaseUrl"] = TevrinAuthFactory.WebOrigin });
        var startup = app.Services.GetServices<IHostedService>().OfType<SignInProviderStartupSync>().Single();
        await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(30), Ct);
        return app;
    }

    /// <summary>
    /// From <c>/api/auth/signin</c> to the Sign in page, "Continue with Bitbucket", Bitbucket's authorize page (another site,
    /// so the browser stops there) and Bitbucket's redirect back to <c>api</c>, stopping before the ticket URL on <c>auth</c>.
    /// </summary>
    private static async Task<Uri> TicketUrlAsync(CrossHostBrowser browser, string returnUrl = "/home")
    {
        var signIn = await browser.GoAsync("/api/auth/signin?returnUrl=" + Uri.EscapeDataString(returnUrl));
        Assert.True(signIn.IsAuthPage("/account/signin"), signIn.Url.ToString());
        var button = BitbucketButton().Match(signIn.Html);
        Assert.True(button.Success, "The Sign in page offers Continue with Bitbucket.");

        var atBitbucket = await browser.GoAsync(new Uri(CrossHostBrowser.AuthOrigin, WebUtility.HtmlDecode(button.Groups["href"].Value)).AbsoluteUri);
        Assert.NotEqual(CrossHostBrowser.WebOrigin.Host, atBitbucket.Url.Host);
        Assert.NotEqual(CrossHostBrowser.AuthOrigin.Host, atBitbucket.Url.Host);
        Assert.NotNull(browser.AuthCookie(SignInTicketRules.BindingCookieName, Ticket));
        var state = QueryHelpers.ParseQuery(atBitbucket.Url.Query)["state"].ToString();

        var handedOff = await browser.GoAsync(
            $"/api/auth/bitbucket/callback?code=the-code&state={Uri.EscapeDataString(state)}", u => u.AbsolutePath == Ticket);
        Assert.Equal(CrossHostBrowser.AuthOrigin.Host, handedOff.Url.Host);
        Assert.Equal(Ticket, handedOff.Url.AbsolutePath);
        return handedOff.Url;
    }

    private async Task<AppUser> CreateUserAsync(string email)
    {
        await using var scope = _auth.Services.CreateAsyncScope();
        var user = new AppUser { Email = email, UserName = email, Name = "Ticket User" };
        Assert.True((await scope.ServiceProvider.GetRequiredService<TevrinAccounts>().CreateAsync(user, TevrinApiFactory.Password, Ct)).Succeeded);
        return user;
    }

    private static string NewEmail() => $"ticket-{Guid.NewGuid():N}@tevrin.test";

    private static void AssertError(Landing page, SignInTicketOutcome outcome)
    {
        Assert.True(page.IsAuthPage("/account/error"), page.Url.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, page.Status);
        Assert.Contains(SignInTicketRules.ErrorMessage(outcome)!, page.Text, StringComparison.Ordinal);
        Assert.Contains("Sign in again", page.Text, StringComparison.Ordinal);
    }

    private static Task<bool> HasBitbucketConnectionAsync(WebApplicationFactory<Program> app, Guid userId) =>
        ProjectApi.WithDbAsync(app, db => db.GitConnections.AnyAsync(c => c.UserId == userId && c.Provider == GitHostKind.Bitbucket, Ct));

    // ---- row 1: sign_in; row 2: already used ----

    [Fact]
    public async Task FR539_row1_a_sign_in_ticket_with_its_binding_signs_in_on_both_hosts_and_row2_a_second_use_is_refused()
    {
        var email = NewEmail();
        await using var app = await AppAsync(BitbucketHarness.SignInBitbucket(BitbucketHarness.NewUuid(), "nadia", email));
        using var browser = new CrossHostBrowser(app, _auth);
        var ticketUrl = await TicketUrlAsync(browser, "/build");

        var landed = await browser.GoAsync(ticketUrl.AbsoluteUri);

        Assert.True(landed.IsWebPage("/build"), $"{landed.Url} after {string.Join(" → ", landed.Visited)}");
        Assert.NotNull(browser.AuthCookie("tevrin.idp"));
        Assert.Null(browser.AuthCookie(SignInTicketRules.BindingCookieName, Ticket));
        var (status, me) = await browser.MeAsync();
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(email, me!.Email);
        Assert.True(await HasBitbucketConnectionAsync(app, me.Id));
        var stored = await IdpTickets.FindAsync(app, IdpTickets.TicketOf(app, ticketUrl.AbsoluteUri));
        Assert.Equal((SignInTicketPurposes.SignIn, SignInTicketRules.BitbucketIdp, me.Id), (stored.Purpose, stored.Idp, stored.UserId));
        Assert.NotNull(stored.UsedAt);

        // Row 2: the same browser, and another one (the spec's copied URL), get "already been used".
        AssertError(await browser.GoAsync(ticketUrl.AbsoluteUri), SignInTicketOutcome.AlreadyUsed);
        using var other = new CrossHostBrowser(app, _auth);
        AssertError(await other.GoAsync(ticketUrl.AbsoluteUri), SignInTicketOutcome.AlreadyUsed);
        Assert.Null(other.AuthCookie("tevrin.idp"));
    }

    // ---- row 3: expired ----

    [Fact]
    public async Task FR539_row3_a_ticket_redeemed_after_60_seconds_has_expired()
    {
        await using var app = await AppAsync(BitbucketHarness.SignInBitbucket(BitbucketHarness.NewUuid(), "omar", NewEmail()));
        using var browser = new CrossHostBrowser(app, _auth);
        var ticketUrl = await TicketUrlAsync(browser);
        await using var later = _auth.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(new ShiftedClock(SignInTicketRules.Lifetime + TimeSpan.FromSeconds(1)))));
        using var sameBrowserLater = new CrossHostBrowser(app, later, browser.Cookies);

        var page = await sameBrowserLater.GoAsync(ticketUrl.AbsoluteUri);

        AssertError(page, SignInTicketOutcome.Expired);
        Assert.Null(sameBrowserLater.AuthCookie("tevrin.idp"));
    }

    // ---- row 4: a missing or different binding cookie ----

    [Theory]
    [InlineData("missing")]
    [InlineData("different")]
    public async Task FR539_row4_a_valid_ticket_without_this_browsers_binding_is_burned(string binding)
    {
        await using var app = await AppAsync(BitbucketHarness.SignInBitbucket(BitbucketHarness.NewUuid(), "pia", NewEmail()));
        using var browser = new CrossHostBrowser(app, _auth);
        var ticketUrl = await TicketUrlAsync(browser);
        var cookie = browser.AuthCookie(SignInTicketRules.BindingCookieName, Ticket)!;
        if (binding == "missing")
        {
            cookie.Expired = true;
        }
        else
        {
            cookie.Value = SignInTicketRules.Format(new byte[SignInTicketRules.SecretBytes]);
        }

        var page = await browser.GoAsync(ticketUrl.AbsoluteUri);

        AssertError(page, SignInTicketOutcome.BindingMismatch);
        Assert.Null(browser.AuthCookie("tevrin.idp"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.MeAsync()).Status);
        Assert.NotNull((await IdpTickets.FindAsync(app, IdpTickets.TicketOf(app, ticketUrl.AbsoluteUri))).UsedAt);
    }

    // ---- row 5: unknown ----

    [Fact]
    public async Task FR539_row5_an_unknown_ticket_gets_the_error_and_counts_toward_10_a_minute_per_ip()
    {
        using var browser = new CrossHostBrowser(api, _auth);
        static string Unknown() => SignInTicketRules.Format(System.Security.Cryptography.RandomNumberGenerator.GetBytes(SignInTicketRules.SecretBytes));

        for (var i = 0; i < 10; i++)
        {
            AssertError(await browser.GoAsync(new Uri(CrossHostBrowser.AuthOrigin, Ticket + "?ticket=" + Unknown()).AbsoluteUri), SignInTicketOutcome.Unknown);
        }

        var limited = await browser.GoAsync(new Uri(CrossHostBrowser.AuthOrigin, Ticket + "?ticket=" + Unknown()).AbsoluteUri);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.Status);
        Assert.Contains("Too many requests. Wait a minute and try again.", limited.Text, StringComparison.Ordinal);
        Assert.Null(browser.AuthCookie("tevrin.idp"));
    }

    // ---- rows 6 and 7: link, then the right password and link completion ----

    [Fact]
    public async Task FR539_row6_row7_a_link_ticket_asks_for_the_password_then_links_completes_on_api_and_signs_in()
    {
        var owner = await CreateUserAsync(NewEmail());
        await using var app = await AppAsync(BitbucketHarness.SignInBitbucket(BitbucketHarness.NewUuid(), "quinn", owner.Email!));
        using var browser = new CrossHostBrowser(app, _auth);
        var ticketUrl = await TicketUrlAsync(browser, "/connections");

        var linkPage = await browser.GoAsync(ticketUrl.AbsoluteUri);

        Assert.True(linkPage.IsAuthPage(Ticket), linkPage.Url.ToString());
        Assert.Equal(HttpStatusCode.OK, linkPage.Status);
        Assert.Contains("Link Bitbucket to your account", linkPage.Text, StringComparison.Ordinal);
        Assert.Contains(owner.Email!, linkPage.Text, StringComparison.Ordinal);
        Assert.Null(browser.AuthCookie("tevrin.idp"));

        var landed = await browser.SubmitAsync(linkPage, new Dictionary<string, string> { ["Password"] = TevrinApiFactory.Password });

        Assert.True(landed.IsWebPage("/connections"), $"{landed.Url} after {string.Join(" → ", landed.Visited)}");
        Assert.Contains(landed.Visited, u => u.Host == CrossHostBrowser.WebOrigin.Host && u.AbsolutePath == "/api/auth/bitbucket/link/complete");
        Assert.Equal(owner.Id, (await browser.MeAsync()).User!.Id);
        Assert.True(await HasBitbucketConnectionAsync(app, owner.Id));
        var stored = await IdpTickets.FindAsync(app, IdpTickets.TicketOf(app, ticketUrl.AbsoluteUri));
        Assert.Equal(SignInTicketPurposes.Link, stored.Purpose);
        Assert.NotNull(stored.ConfirmedAt);
        Assert.True(await ProjectApi.WithDbAsync(app, db => db.UserExternalLogins.AnyAsync(l => l.UserId == owner.Id && l.Provider == ExternalLoginProvider.Bitbucket, Ct)));
    }

    // ---- row 8: link, 3 wrong passwords ----

    [Fact]
    public async Task FR539_row8_three_wrong_passwords_on_the_link_page_burn_the_ticket_and_count_toward_lockout()
    {
        var owner = await CreateUserAsync(NewEmail());
        await using var app = await AppAsync(BitbucketHarness.SignInBitbucket(BitbucketHarness.NewUuid(), "rafa", owner.Email!));
        using var browser = new CrossHostBrowser(app, _auth);
        var ticketUrl = await TicketUrlAsync(browser);
        var page = await browser.GoAsync(ticketUrl.AbsoluteUri);
        var wrong = new Dictionary<string, string> { ["Password"] = "Wrong-passw0rd" };

        for (var i = 0; i < 2; i++)
        {
            page = await browser.SubmitAsync(page, wrong);
            Assert.True(page.IsAuthPage(Ticket), page.Url.ToString());
            Assert.Contains(SignInTicketRules.WrongPasswordMessage, page.Text, StringComparison.Ordinal);
        }

        var third = await browser.SubmitAsync(page, wrong);

        AssertError(third, SignInTicketOutcome.TooManyPasswords);
        var stored = await IdpTickets.FindAsync(app, IdpTickets.TicketOf(app, ticketUrl.AbsoluteUri));
        Assert.Equal(3, stored.PasswordAttempts);
        Assert.NotNull(stored.UsedAt);
        Assert.Null(stored.ConfirmedAt);
        Assert.False(await HasBitbucketConnectionAsync(app, owner.Id));
        Assert.Null(browser.AuthCookie("tevrin.idp"));
        await using var scope = _auth.Services.CreateAsyncScope();
        Assert.Equal(3, (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByIdAsync(owner.Id.ToString()))!.AccessFailedCount);
        // The ticket is spent: opening it again is "already been used".
        AssertError(await browser.GoAsync(ticketUrl.AbsoluteUri), SignInTicketOutcome.AlreadyUsed);
    }

    /// <summary>The system clock moved by <paramref name="offset"/> (the auth host's view of "now").</summary>
    private sealed class ShiftedClock(TimeSpan offset) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + offset;
    }

    [GeneratedRegex("""href="(?<href>/account/external/start\?provider=bitbucket[^"]*)""")]
    private static partial Regex BitbucketButton();
}
