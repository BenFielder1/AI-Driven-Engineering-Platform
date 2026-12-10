using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Domain.Accounts;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.UnitTests.Publishing;

/// <summary>FR-482 (invite list limits and addresses), FR-483 (verification links) and FR-485 (search and filters)
/// (1.0.0, M101).</summary>
public class MarketplaceRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FR482_addresses_are_trimmed_kept_as_typed_and_repeats_dropped_case_insensitively()
    {
        var result = PackInviteRules.Normalize([" Ana@Acme.test ", "raj@acme.test", "ana@acme.test"]);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Ana@Acme.test", "raj@acme.test"], result.Value);
    }

    [Fact]
    public void FR482_every_bad_address_is_listed_at_once_as_VALIDATION()
    {
        var result = PackInviteRules.Normalize(["ok@acme.test", "not-an-email", "two@@acme.test", "space @acme.test", null, "nodot@localhost"]);

        Assert.Equal(EngineErrorCodes.Validation, result.Error!.Code);
        Assert.Equal(["emails[1]", "emails[2]", "emails[3]", "emails[4]", "emails[5]"], result.Error.Details.Select(d => d.Split(':')[0]));
    }

    [Fact]
    public void FR482_no_addresses_or_more_than_200_at_once_is_VALIDATION()
    {
        Assert.Equal(EngineErrorCodes.Validation, PackInviteRules.Normalize([]).Error!.Code);
        Assert.Equal(EngineErrorCodes.Validation, PackInviteRules.Normalize(null).Error!.Code);
        Assert.Equal(EngineErrorCodes.Validation, PackInviteRules.Normalize([.. Enumerable.Range(0, 201).Select(i => $"u{i}@acme.test")]).Error!.Code);
        Assert.True(PackInviteRules.Normalize([.. Enumerable.Range(0, 200).Select(i => $"u{i}@acme.test")]).IsSuccess);
    }

    [Fact]
    public void FR482_a_pack_invites_at_most_200_addresses_LIMIT_EXCEEDED()
    {
        Assert.Null(PackInviteRules.CheckLimit(199, 1));
        Assert.Null(PackInviteRules.CheckLimit(200, 0));
        var full = PackInviteRules.CheckLimit(200, 1);
        Assert.Equal((EngineErrorCodes.LimitExceeded, PackInviteRules.Limit), (full!.Code, full.Reason));
        Assert.NotNull(PackInviteRules.CheckLimit(150, 51));
    }

    [Fact]
    public void FR482_only_addresses_not_yet_invited_are_added()
    {
        Assert.Equal(["raj@acme.test"], PackInviteRules.NewAddresses(["ANA@acme.test", "raj@acme.test"], ["Ana@Acme.test"]));
        Assert.Empty(PackInviteRules.NewAddresses(["ana@acme.test"], ["Ana@Acme.test"]));
    }

    [Fact]
    public void FR483_a_token_is_43_base64url_characters_and_only_its_sha256_is_stored()
    {
        var token = EmailVerificationRules.Format(new byte[EmailVerificationRules.SecretBytes]);

        Assert.True(EmailVerificationRules.IsWellFormed(token));
        Assert.Equal(43, token.Length);
        Assert.Equal(64, EmailVerificationRules.Hash(token).Length);
        Assert.NotEqual(token, EmailVerificationRules.Hash(token));
        Assert.False(EmailVerificationRules.IsWellFormed(token + "="));
        Assert.False(EmailVerificationRules.IsWellFormed(null));
        Assert.Throws<ArgumentException>(() => EmailVerificationRules.Format(new byte[16]));
    }

    [Fact]
    public void FR483_a_link_confirms_once_within_24_hours_and_only_for_the_address_it_was_sent_to()
    {
        var expires = EmailVerificationRules.ExpiresAt(Now);
        Assert.Equal(Now.AddHours(24), expires);

        Assert.Null(EmailVerificationRules.Check(expires, null, "ana@acme.test", "Ana@Acme.test", Now.AddHours(23)));
        Assert.Equal(EmailVerificationRules.LinkUsed, EmailVerificationRules.Check(expires, Now, "ana@acme.test", "ana@acme.test", Now)!.Code);
        Assert.Equal(EmailVerificationRules.LinkExpired, EmailVerificationRules.Check(expires, null, "ana@acme.test", "ana@acme.test", expires)!.Code);
        Assert.Equal(EmailVerificationRules.LinkExpired, EmailVerificationRules.Check(expires, null, "ana@acme.test", "ana@other.test", Now)!.Code);
    }

    [Fact]
    public void FR483_the_link_codes_are_the_error_tables_LINK_EXPIRED_and_LINK_USED()
    {
        Assert.Equal(ErrorCodes.LinkExpired, EmailVerificationRules.LinkExpired);
        Assert.Equal(ErrorCodes.LinkUsed, EmailVerificationRules.LinkUsed);
    }

    [Fact]
    public void FR485_filter_wire_values() =>
        Assert.Equal(["official", "public", "private_invited"], EnumStrings.Values<MarketplaceFilter>());

    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData("triage", null, null, true)] // title
    [InlineData("SUPPORT TICKETS", null, null, true)] // summary, case-insensitive
    [InlineData("ops", null, null, true)] // part of a tag
    [InlineData("billing", null, null, false)]
    [InlineData(null, null, "support", true)]
    [InlineData(null, null, "sup", false)] // the tag filter matches a whole tag
    [InlineData(null, MarketplaceFilter.Public, null, true)]
    [InlineData(null, MarketplaceFilter.Official, null, false)]
    [InlineData(null, MarketplaceFilter.PrivateInvited, null, false)]
    [InlineData("triage", MarketplaceFilter.Public, "devops", true)]
    public void FR485_search_matches_title_summary_and_tags_and_filters_narrow_it(string? search, MarketplaceFilter? filter, string? tag, bool matches)
    {
        var entry = new MarketplaceEntry(IsOfficial: false, IsPublic: true, "Acme triage", "Sorts support tickets by urgency.", ["support", "devops"]);

        Assert.Equal(matches, MarketplaceSearch.Matches(entry, search, filter, tag));
    }

    [Fact]
    public void FR485_official_packs_match_only_the_official_filter_and_private_ones_only_private_invited()
    {
        var official = new MarketplaceEntry(IsOfficial: true, IsPublic: true, "Impulse coaching", "Plans training.", ["coaching"]);
        var invited = new MarketplaceEntry(IsOfficial: false, IsPublic: false, "Acme", "Private.", []);

        Assert.True(MarketplaceSearch.Matches(official, null, MarketplaceFilter.Official, null));
        Assert.False(MarketplaceSearch.Matches(official, null, MarketplaceFilter.Public, null));
        Assert.True(MarketplaceSearch.Matches(invited, null, MarketplaceFilter.PrivateInvited, null));
        Assert.False(MarketplaceSearch.Matches(invited, null, MarketplaceFilter.Public, null));
    }
}
