using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Auth;
using Tevrin.Domain.Entities;
using Tevrin.Platform.Accounts;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.IntegrationTests.Support;

/// <summary>
/// FR-537, §4.125 (1.0.0, M109): the Git-host handoff on <c>api</c>'s side. A sign-in started from the auth host's Sign in
/// page carries <c>idpBinding</c> (the SHA-256 of the browser's <c>tevrin.idp.bind</c> cookie) and ends with a redirect to
/// <c>{Auth:Issuer}account/external?ticket=…</c>. These helpers read the ticket and stand in for <c>auth</c>'s part
/// (redeeming it, or confirming a link with the password), which M110's cross-host tests run for real.
/// </summary>
public static class IdpTickets
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The value of the browser's binding cookie on the auth host in these tests.</summary>
    public const string Binding = "integration-test-binding-cookie";

    /// <summary>A Sign in page's authorize request, the only return URL a ticket keeps.</summary>
    public const string AuthorizeReturnUrl = "/connect/authorize?client_id=tevrin-web&response_type=code&state=s";

    public static string BindingHash => SignInTicketRules.Hash(Binding);

    /// <summary>The plain ticket of a handoff redirect (asserting it goes to <c>account/external</c> on the issuer).</summary>
    public static string TicketOf(WebApplicationFactory<Program> app, string location)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(location);
        var prefix = WebSignInUrls.AccountExternal(app.Services.GetRequiredService<WebSignInSettings>().Issuer, string.Empty);
        Assert.StartsWith(prefix, location, StringComparison.Ordinal);
        var ticket = Uri.UnescapeDataString(location[prefix.Length..]);
        Assert.True(SignInTicketRules.IsWellFormed(ticket), "the ticket is 43 base64url characters");
        return ticket;
    }

    /// <summary>The stored ticket (only its SHA-256 is in the database).</summary>
    public static Task<SignInTicket> FindAsync(WebApplicationFactory<Program> app, string ticket) =>
        ProjectApi.WithDbAsync(app, db => db.SignInTickets.AsNoTracking().SingleAsync(t => t.TokenHash == SignInTicketRules.Hash(ticket), Ct));

    /// <summary>
    /// §4.125 row 1, standing in for <c>auth</c>: checks the redirect is a <c>sign_in</c> ticket bound to this browser, uses
    /// it, and signs <paramref name="browser"/> in on <c>api</c> as the ticket's account (as the OIDC callback would).
    /// </summary>
    public static async Task<SignInTicket> SignInAsync(WebApplicationFactory<Program> app, ApiSession browser, string location)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var stored = await FindAsync(app, TicketOf(app, location));
        Assert.Equal(SignInTicketOutcome.SignIn, SignInTicketRules.Redeem(State(stored), Binding, DateTimeOffset.UtcNow));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<SignInTicketStore>().UseAsync(stored.Id, Ct));
        }

        var email = await ProjectApi.WithDbAsync(app, db => db.Users.Where(u => u.Id == stored.UserId).Select(u => u.Email).SingleAsync(Ct));
        await browser.SignInWithSeamAsync(email!);
        return stored;
    }

    /// <summary>
    /// §4.125 row 7, standing in for <c>auth</c>: the account's owner entered the right password on the Link page, so the
    /// Git-host login is added and the ticket confirmed. Returns the plain ticket for <c>/api/auth/{host}/link/complete</c>.
    /// </summary>
    public static async Task<(string Ticket, SignInTicket Stored)> ConfirmLinkAsync(WebApplicationFactory<Program> app, string location)
    {
        var ticket = TicketOf(app, location);
        var stored = await FindAsync(app, ticket);
        Assert.Equal(SignInTicketOutcome.ShowLinkPage, SignInTicketRules.Redeem(State(stored), Binding, DateTimeOffset.UtcNow));
        await using var scope = app.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<GitHostLoginLinker>().AddLoginAsync(stored.UserId, stored.Idp, stored.ProviderKey!, Ct));
        Assert.True(await scope.ServiceProvider.GetRequiredService<SignInTicketStore>().ConfirmAsync(stored.Id, Ct));
        return (ticket, stored);
    }

    /// <summary>A ticket made directly (for a forged or another account's ticket).</summary>
    public static async Task<string> CreateAsync(
        WebApplicationFactory<Program> app, string purpose, Guid userId, string idp, string? providerKey, bool confirm)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<SignInTicketStore>();
        var ticket = await store.CreateAsync(purpose, userId, idp, providerKey, BindingHash, null, Ct);
        if (confirm)
        {
            Assert.True(await store.ConfirmAsync((await store.FindAsync(ticket, Ct))!.Id, Ct));
        }

        return ticket;
    }

    /// <summary><c>GET /api/auth/{host}/link/complete?ticket=…</c>: the redirect.</summary>
    public static async Task<string> CompleteLinkAsync(ApiSession browser, string host, string ticket)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var response = await browser.Client.GetAsync(new Uri($"/api/auth/{host}/link/complete?ticket={Uri.EscapeDataString(ticket)}", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return response.Headers.Location!.OriginalString;
    }

    /// <summary>Where a completed link sends the browser: a fresh OIDC sign-in.</summary>
    public const string AfterLink = "/api/auth/signin?returnUrl=%2Fhome";

    private static SignInTicketState State(SignInTicket stored) =>
        new(stored.Purpose, stored.BindingHash, stored.ExpiresAt, stored.UsedAt);
}
