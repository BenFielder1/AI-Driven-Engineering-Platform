using Tevrin.Auth.Account;
using Tevrin.Auth.Pages.Account;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-537, §4.125 (1.0.0, M109): the sign-in ticket rules, row by row, and the worked example.</summary>
public class SignInTicketRulesTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 12, 10, 0, 20, TimeSpan.Zero);
    private const string BindingValue = "binding-cookie-value";

    private static SignInTicketState Ticket(string purpose = SignInTicketPurposes.SignIn, DateTimeOffset? usedAt = null) =>
        new(purpose, SignInTicketRules.Hash(BindingValue), SignInTicketRules.ExpiresAt(Created), usedAt);

    // ---- The ticket ----

    [Fact]
    public void FR537_a_ticket_is_43_base64url_characters_of_32_bytes_stored_as_its_sha256_hex()
    {
        var ticket = SignInTicketRules.Format(new byte[32]);

        Assert.Equal(43, ticket.Length);
        Assert.True(SignInTicketRules.IsWellFormed(ticket));
        Assert.Matches("^[0-9a-f]{64}$", SignInTicketRules.Hash(ticket));
        Assert.Throws<ArgumentException>(() => SignInTicketRules.Format(new byte[16]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+")]
    public void FR537_a_malformed_ticket_is_refused_before_any_lookup(string? ticket) =>
        Assert.False(SignInTicketRules.IsWellFormed(ticket));

    [Fact]
    public void FR537_a_ticket_expires_60_seconds_after_it_is_made() =>
        Assert.Equal(Created.AddSeconds(60), SignInTicketRules.ExpiresAt(Created));

    [Fact]
    public void FR537_idpBinding_is_64_lowercase_hex_characters()
    {
        Assert.True(SignInTicketRules.IsBindingHash(SignInTicketRules.Hash(BindingValue)));
        Assert.False(SignInTicketRules.IsBindingHash(SignInTicketRules.Hash(BindingValue).ToUpperInvariant()));
        Assert.False(SignInTicketRules.IsBindingHash("abc"));
        Assert.False(SignInTicketRules.IsBindingHash(null));
    }

    [Fact]
    public void FR537_the_binding_matches_only_the_cookie_whose_hash_it_is()
    {
        var hash = SignInTicketRules.Hash(BindingValue);

        Assert.True(SignInTicketRules.BindingMatches(BindingValue, hash));
        Assert.False(SignInTicketRules.BindingMatches("another-browser", hash));
        Assert.False(SignInTicketRules.BindingMatches(null, hash));
        Assert.False(SignInTicketRules.BindingMatches(string.Empty, hash));
        Assert.False(SignInTicketRules.BindingMatches(hash, hash));
    }

    // ---- Redemption: one test per §4.125 row ----

    [Fact]
    public void FR537_row1_sign_in_unused_not_expired_with_the_binding_signs_in() =>
        Assert.Equal(SignInTicketOutcome.SignIn, SignInTicketRules.Redeem(Ticket(), BindingValue, Created.AddSeconds(1)));

    [Theory]
    [InlineData(SignInTicketPurposes.SignIn)]
    [InlineData(SignInTicketPurposes.Link)]
    public void FR537_row2_any_used_ticket_is_already_used_whatever_the_binding(string purpose)
    {
        var used = Ticket(purpose, usedAt: Created.AddSeconds(1));

        Assert.Equal(SignInTicketOutcome.AlreadyUsed, SignInTicketRules.Redeem(used, BindingValue, Created.AddSeconds(2)));
        Assert.Equal(SignInTicketOutcome.AlreadyUsed, SignInTicketRules.Redeem(used, null, Created.AddSeconds(2)));
        Assert.Equal(SignInTicketOutcome.AlreadyUsed, SignInTicketRules.Redeem(used, BindingValue, Created.AddMinutes(5)));
        Assert.Equal("This sign-in link has already been used. Sign in again.", SignInTicketRules.ErrorMessage(SignInTicketOutcome.AlreadyUsed));
    }

    [Theory]
    [InlineData(SignInTicketPurposes.SignIn, 60)]
    [InlineData(SignInTicketPurposes.Link, 61)]
    public void FR537_row3_any_expired_ticket_is_expired_whatever_the_binding(string purpose, int secondsAfterCreation)
    {
        var at = Created.AddSeconds(secondsAfterCreation);

        Assert.Equal(SignInTicketOutcome.Expired, SignInTicketRules.Redeem(Ticket(purpose), BindingValue, at));
        Assert.Equal(SignInTicketOutcome.Expired, SignInTicketRules.Redeem(Ticket(purpose), null, at));
        Assert.Equal("This sign-in link has expired. Sign in again.", SignInTicketRules.ErrorMessage(SignInTicketOutcome.Expired));
    }

    [Theory]
    [InlineData(SignInTicketPurposes.SignIn, null)]
    [InlineData(SignInTicketPurposes.SignIn, "someone-elses-binding")]
    [InlineData(SignInTicketPurposes.Link, null)]
    [InlineData(SignInTicketPurposes.Link, "someone-elses-binding")]
    public void FR537_row4_a_valid_ticket_without_the_binding_is_burned(string purpose, string? cookie)
    {
        var outcome = SignInTicketRules.Redeem(Ticket(purpose), cookie, Created.AddSeconds(1));

        Assert.Equal(SignInTicketOutcome.BindingMismatch, outcome);
        Assert.True(SignInTicketRules.Burns(outcome));
        Assert.Equal("We couldn't finish signing you in. Sign in again.", SignInTicketRules.ErrorMessage(outcome));
    }

    [Fact]
    public void FR537_row5_an_unknown_ticket_gives_the_same_error_and_counts_toward_the_ip_limit()
    {
        var outcome = SignInTicketRules.Redeem(null, BindingValue, Created);

        Assert.Equal(SignInTicketOutcome.Unknown, outcome);
        Assert.Equal(SignInTicketRules.ErrorMessage(SignInTicketOutcome.BindingMismatch), SignInTicketRules.ErrorMessage(outcome));
        Assert.Equal(10, SignInTicketRules.UnknownTicketsPerIpPerMinute);
        Assert.False(SignInTicketRules.Burns(outcome));
    }

    [Fact]
    public void FR537_row6_link_unused_not_expired_with_the_binding_shows_the_link_page()
    {
        var outcome = SignInTicketRules.Redeem(Ticket(SignInTicketPurposes.Link), BindingValue, Created.AddSeconds(1));

        Assert.Equal(SignInTicketOutcome.ShowLinkPage, outcome);
        Assert.False(SignInTicketRules.Burns(outcome));
    }

    [Fact]
    public void FR537_row7_link_with_the_right_password_links_and_uses_the_ticket()
    {
        var outcome = SignInTicketRules.LinkPassword(Ticket(SignInTicketPurposes.Link), BindingValue, Created.AddSeconds(5), passwordRight: true, failedSoFar: 2);

        Assert.Equal(SignInTicketOutcome.Linked, outcome);
        Assert.True(SignInTicketRules.Burns(outcome));
    }

    [Fact]
    public void FR537_row8_link_with_3_wrong_passwords_burns_the_ticket()
    {
        var ticket = Ticket(SignInTicketPurposes.Link);
        var at = Created.AddSeconds(5);

        Assert.Equal(SignInTicketOutcome.WrongPassword, SignInTicketRules.LinkPassword(ticket, BindingValue, at, passwordRight: false, failedSoFar: 0));
        Assert.Equal(SignInTicketOutcome.WrongPassword, SignInTicketRules.LinkPassword(ticket, BindingValue, at, passwordRight: false, failedSoFar: 1));
        var third = SignInTicketRules.LinkPassword(ticket, BindingValue, at, passwordRight: false, failedSoFar: 2);

        Assert.Equal(SignInTicketOutcome.TooManyPasswords, third);
        Assert.True(SignInTicketRules.Burns(third));
        Assert.False(SignInTicketRules.Burns(SignInTicketOutcome.WrongPassword));
        Assert.Equal("That password isn't right.", SignInTicketRules.WrongPasswordMessage);
    }

    [Theory]
    [InlineData(1, SignInTicketOutcome.WrongPassword)]
    [InlineData(2, SignInTicketOutcome.WrongPassword)]
    [InlineData(3, SignInTicketOutcome.TooManyPasswords)]
    [InlineData(4, SignInTicketOutcome.TooManyPasswords)]
    [InlineData(null, SignInTicketOutcome.AlreadyUsed)]
    public void FR537_row8_the_atomic_count_decides_the_outcome(int? attemptsAfter, SignInTicketOutcome outcome) =>
        Assert.Equal(outcome, SignInTicketRules.WrongPasswordCounted(attemptsAfter));

    [Fact]
    public void FR537_link_completion_continues_the_tickets_authorization_request_on_the_issuer()
    {
        var issuer = new Uri("https://auth.tevrin.test/");

        Assert.Equal(
            "https://auth.tevrin.test/connect/authorize?client_id=tevrin-web&state=s",
            WebSignInUrls.AuthorizeContinuation(issuer, "/connect/authorize?client_id=tevrin-web&state=s"));
        Assert.Null(WebSignInUrls.AuthorizeContinuation(issuer, string.Empty));
        Assert.Null(WebSignInUrls.AuthorizeContinuation(issuer, "/home"));
        Assert.Null(WebSignInUrls.AuthorizeContinuation(issuer, "https://evil.example/connect/authorize?x=1"));
    }

    [Fact]
    public void FR537_the_link_form_needs_the_ticket_to_still_redeem_to_the_link_page()
    {
        var at = Created.AddSeconds(5);

        Assert.Equal(SignInTicketOutcome.BindingMismatch,
            SignInTicketRules.LinkPassword(Ticket(SignInTicketPurposes.Link), "other", at, passwordRight: true, failedSoFar: 0));
        Assert.Equal(SignInTicketOutcome.Expired,
            SignInTicketRules.LinkPassword(Ticket(SignInTicketPurposes.Link), BindingValue, Created.AddMinutes(2), passwordRight: true, failedSoFar: 0));
        Assert.Equal(SignInTicketOutcome.AlreadyUsed,
            SignInTicketRules.LinkPassword(Ticket(SignInTicketPurposes.Link, usedAt: at), BindingValue, at, passwordRight: true, failedSoFar: 0));
        // A sign_in ticket can't be posted to the Link form.
        Assert.Equal(SignInTicketOutcome.BindingMismatch,
            SignInTicketRules.LinkPassword(Ticket(), BindingValue, at, passwordRight: true, failedSoFar: 0));
    }

    [Fact]
    public void FR537_the_worked_example_the_copied_ticket_is_already_used_in_another_browser()
    {
        // GitHub done at 10:00:20: the ticket expires at 10:01:20; redeemed at 10:00:21 in the same browser.
        var ticket = Ticket();
        Assert.Equal(Created.AddSeconds(60), ticket.ExpiresAt);
        Assert.Equal(SignInTicketOutcome.SignIn, SignInTicketRules.Redeem(ticket, BindingValue, Created.AddSeconds(1)));

        // Copied into another browser at 10:00:30: no binding cookie, and the ticket is used.
        var used = ticket with { UsedAt = Created.AddSeconds(1) };
        Assert.Equal(SignInTicketOutcome.AlreadyUsed, SignInTicketRules.Redeem(used, null, Created.AddSeconds(10)));
    }

    // ---- Link completion on api ----

    [Fact]
    public void FR537_link_completion_needs_a_confirmed_unexpired_link_ticket_of_the_pending_user_and_identity()
    {
        var user = Guid.NewGuid();
        var now = Created.AddSeconds(30);
        var expires = SignInTicketRules.ExpiresAt(Created);

        Assert.True(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.Link, now, expires, user, "42", user, "42", now));
        Assert.False(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.Link, null, expires, user, "42", user, "42", now));
        Assert.False(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.Link, now, expires, user, "42", user, "42", expires));
        Assert.False(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.SignIn, now, expires, user, "42", user, "42", now));
        Assert.False(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.Link, now, expires, user, "42", Guid.NewGuid(), "42", now));
        Assert.False(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.Link, now, expires, user, "42", null, null, now));
        Assert.False(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.Link, now, expires, user, "42", user, "43", now));
        Assert.False(SignInTicketRules.CanCompleteLink(SignInTicketPurposes.Link, now, expires, user, null, user, null, now));
    }

    // ---- idp, addresses and return URLs ----

    [Fact]
    public void FR537_the_idp_values_are_github_gitlab_instance_and_bitbucket()
    {
        var instance = Guid.Parse("0193b2c4-0000-7000-8000-000000000001");

        Assert.Equal("gitlab:0193b2c4-0000-7000-8000-000000000001", SignInTicketRules.GitLabIdp(instance));
        Assert.Equal(instance, SignInTicketRules.GitLabInstanceOf(SignInTicketRules.GitLabIdp(instance)));
        Assert.Equal("github", SignInTicketRules.HostOf("github"));
        Assert.Equal("gitlab", SignInTicketRules.HostOf(SignInTicketRules.GitLabIdp(instance)));
        Assert.Equal("bitbucket", SignInTicketRules.HostOf("bitbucket"));
        Assert.Null(SignInTicketRules.HostOf("local"));
        Assert.Null(SignInTicketRules.HostOf("gitlab:not-a-guid"));
        Assert.Null(SignInTicketRules.GitLabInstanceOf("github"));
    }

    [Fact]
    public void FR537_api_hands_over_to_account_external_on_the_issuer()
    {
        Assert.Equal(
            "https://auth.tevrin.test/account/external?ticket=abc-_1",
            WebSignInUrls.AccountExternal(new Uri("https://auth.tevrin.test/"), "abc-_1"));
        Assert.Equal(
            "https://auth.tevrin.test/account/external?ticket=t",
            WebSignInUrls.AccountExternal(new Uri("https://auth.tevrin.test"), "t"));
    }

    [Theory]
    [InlineData("/connect/authorize?client_id=tevrin-web&state=x", true)]
    [InlineData("/connect/authorize", false)]
    [InlineData("https://evil.example/connect/authorize?x=1", false)]
    [InlineData("/connect/authorize?x=\\evil", false)]
    [InlineData("/home", false)]
    [InlineData(null, false)]
    public void FR537_a_tickets_return_url_is_kept_only_when_it_is_the_auth_hosts_authorize_request(string? returnUrl, bool kept) =>
        Assert.Equal(kept, SignInTicketRules.IsAuthorizeReturnUrl(returnUrl));

    // ---- auth: the buttons and the Error page ----

    [Fact]
    public void FR537_a_continue_with_button_starts_on_auth_and_goes_to_apis_start_route_with_the_binding_hash()
    {
        var hash = SignInTicketRules.Hash(BindingValue);
        const string authorize = "/connect/authorize?client_id=tevrin-web&state=s";

        Assert.Equal(
            "/account/external/start?provider=gitlab%3A1&ReturnUrl=%2Fconnect%2Fauthorize%3Fclient_id%3Dtevrin-web%26state%3Ds",
            ExternalSignInStart.Link("gitlab:1", authorize));
        Assert.Equal(
            "https://web.tevrin.test/api/auth/github?idpBinding=" + hash + "&returnUrl=" + Uri.EscapeDataString(authorize),
            ExternalSignInStart.Target("https://web.tevrin.test/", "/api/auth/github", hash, authorize));
        Assert.Equal(
            "https://web.tevrin.test/api/auth/bitbucket/start?mode=signin&idpBinding=" + hash,
            ExternalSignInStart.Target("https://web.tevrin.test", "/api/auth/bitbucket/start?mode=signin", hash, null));
    }

    [Theory]
    [InlineData(SignInTicketOutcome.AlreadyUsed, "This sign-in link has already been used. Sign in again.")]
    [InlineData(SignInTicketOutcome.Expired, "This sign-in link has expired. Sign in again.")]
    [InlineData(SignInTicketOutcome.BindingMismatch, "We couldn't finish signing you in. Sign in again.")]
    [InlineData(SignInTicketOutcome.Unknown, "We couldn't finish signing you in. Sign in again.")]
    [InlineData(SignInTicketOutcome.TooManyPasswords, "We couldn't finish signing you in. Sign in again.")]
    public void FR537_the_error_page_has_the_section_7_2_sentence_for_each_ticket_error(SignInTicketOutcome outcome, string sentence) =>
        Assert.Equal(sentence, ErrorModel.MessageFor(ErrorModel.ReasonFor(outcome)));
}
