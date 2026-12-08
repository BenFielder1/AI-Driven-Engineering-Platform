using Tevrin.Domain.Common;
using Tevrin.Domain.Execution;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.UnitTests.Apps;

/// <summary>FR-475 (1.0.0): initial access tokens: format, hash, one hour, one use, five live per user.</summary>
public class InitialAccessTokenRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FR475_a_token_is_tevrin_iat_and_43_base64url_characters_and_well_formed()
    {
        var token = InitialAccessTokenRules.Format(new byte[32]);

        Assert.Matches("^tevrin_iat_[A-Za-z0-9_-]{43}$", token);
        Assert.True(InitialAccessTokenRules.IsWellFormed(token));
        Assert.Throws<ArgumentException>(() => InitialAccessTokenRules.Format(new byte[16]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tevrin_pat_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("tevrin_iat_short")]
    [InlineData("tevrin_iat_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA!")]
    public void FR475_malformed_tokens_are_refused_before_any_lookup(string? token) =>
        Assert.False(InitialAccessTokenRules.IsWellFormed(token));

    [Fact]
    public void FR475_only_the_sha256_hash_is_stored()
    {
        var token = InitialAccessTokenRules.Format(new byte[32]);

        var hash = InitialAccessTokenRules.Hash(token);

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Equal(hash, InitialAccessTokenRules.Hash(token));
        Assert.DoesNotContain(token, hash, StringComparison.Ordinal);
        Assert.NotEqual(hash, InitialAccessTokenRules.Hash(InitialAccessTokenRules.Format(Enumerable.Repeat((byte)1, 32).ToArray())));
    }

    [Fact]
    public void FR475_a_token_is_valid_for_one_hour()
    {
        var expiresAt = InitialAccessTokenRules.ExpiresAt(Now);

        Assert.Equal(Now.AddHours(1), expiresAt);
        Assert.True(InitialAccessTokenRules.IsUsable(expiresAt, null, Now.AddMinutes(59)));
        Assert.False(InitialAccessTokenRules.IsUsable(expiresAt, null, Now.AddHours(1)));
    }

    [Fact]
    public void FR474_FR475_a_used_token_never_works_again()
    {
        Assert.False(InitialAccessTokenRules.IsUsable(Now.AddHours(1), Now, Now.AddMinutes(1)));
    }

    [Fact]
    public void FR475_a_user_holds_at_most_five_live_tokens()
    {
        Assert.Null(InitialAccessTokenRules.CheckAdd(4));

        var error = InitialAccessTokenRules.CheckAdd(5);

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.LimitExceeded, error.Code);
        Assert.Equal(InitialAccessTokenRules.Limit, error.Reason);
    }

    [Theory]
    [InlineData("Bearer tevrin_iat_x", "tevrin_iat_x")]
    [InlineData("bearer  tevrin_iat_x ", "tevrin_iat_x")]
    [InlineData("Basic abc", null)]
    [InlineData("Bearer ", null)]
    [InlineData(null, null)]
    public void FR474_the_token_is_read_from_a_bearer_authorization_header(string? header, string? expected) =>
        Assert.Equal(expected, InitialAccessTokenRules.FromAuthorization(header));

    [Fact]
    public void FR475_a_leaked_token_is_found_by_the_secret_scanner()
    {
        var token = InitialAccessTokenRules.Format(new byte[32]);

        Assert.NotEmpty(SecretScanner.Scan($"export IAT={token}", "notes.sh"));
    }
}
