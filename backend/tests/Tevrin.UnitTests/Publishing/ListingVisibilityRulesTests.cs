using Tevrin.Platform.Domain.Packs;

namespace Tevrin.UnitTests.Publishing;

/// <summary>§4.108, FR-482, FR-483, FR-485 (1.0.0, M101): who may see a listing, browsing, and the access request rule
/// (M102 calls it). Every row of §4.108's table is a case here.</summary>
public class ListingVisibilityRulesTests
{
    private static readonly string[] Invites = ["Ana@Acme.test", "raj@acme.test"];

    private static readonly ListingFacts PrivateListed = new(IsPublic: false, IsListed: true, IsWithdrawn: false, IsPublished: true);

    private static readonly ListingFacts PrivateUnlisted = PrivateListed with { IsListed = false };

    private static ListingViewer Account(string email, bool verified) => new(IsAdmin: false, IsMember: false, email, verified);

    public static TheoryData<string, ListingViewer, ListingFacts, ListingSight, bool, ListingAccessDecision> S4_108_Table => new()
    {
        { "ana@acme.test, verified", Account("ana@acme.test", true), PrivateListed, ListingSight.Invited, true, ListingAccessDecision.Granted },
        { "raj@acme.test, not verified", Account("raj@acme.test", false), PrivateListed, ListingSight.Hidden, false, ListingAccessDecision.NotFound },
        { "raj+dev@acme.test, verified", Account("raj+dev@acme.test", true), PrivateListed, ListingSight.Hidden, false, ListingAccessDecision.NotFound },
        { "eve@other.test, verified", Account("eve@other.test", true), PrivateListed, ListingSight.Hidden, false, ListingAccessDecision.NotFound },
        { "a Viewer of the pack's engine project, any email", new ListingViewer(false, true, "someone@else.test", false), PrivateListed, ListingSight.Member, true, ListingAccessDecision.Granted },
        { "ana@acme.test, listing unlisted", Account("ana@acme.test", true), PrivateUnlisted, ListingSight.Invited, false, ListingAccessDecision.NotListed },
    };

    [Theory]
    [MemberData(nameof(S4_108_Table))]
    public void S4_108_each_row_of_the_table_sees_or_404s_and_requests_access_as_listed(
        string row, ListingViewer viewer, ListingFacts listing, ListingSight sees, bool inBrowse, ListingAccessDecision access)
    {
        var sight = ListingVisibilityRules.See(listing, viewer, Invites);

        Assert.True(sees == sight, row);
        Assert.True(inBrowse == ListingVisibilityRules.InBrowse(listing, sight), row);
        Assert.True(access == ListingVisibilityRules.RequestAccess(listing, sight), row);
    }

    [Theory]
    [InlineData("ana@acme.test", "Ana@Acme.test", true)]
    [InlineData("  ANA@ACME.TEST ", "Ana@Acme.test", true)]
    [InlineData("ana@acme.test", " ana@acme.test\t", true)]
    [InlineData("raj+dev@acme.test", "raj@acme.test", false)]
    [InlineData("r.a.j@acme.test", "raj@acme.test", false)]
    [InlineData("", "", false)]
    [InlineData(null, "raj@acme.test", false)]
    public void S4_108_addresses_compare_case_insensitively_after_trimming_with_no_rewriting(string? account, string invited, bool matches) =>
        Assert.Equal(matches, ListingVisibilityRules.EmailMatches(account, invited));

    [Fact]
    public void S4_108_a_public_listing_is_visible_to_everyone_and_in_browse_while_listed()
    {
        var listing = PrivateListed with { IsPublic = true };
        var sight = ListingVisibilityRules.See(listing, Account("eve@other.test", false), []);

        Assert.Equal(ListingSight.Public, sight);
        Assert.True(ListingVisibilityRules.InBrowse(listing, sight));
        Assert.Equal(ListingAccessDecision.Granted, ListingVisibilityRules.RequestAccess(listing, sight));
    }

    [Fact]
    public void S4_108_an_admin_sees_every_listing_that_is_not_withdrawn()
    {
        var admin = new ListingViewer(IsAdmin: true, IsMember: false, "admin@tevrin.test", false);

        Assert.Equal(ListingSight.Admin, ListingVisibilityRules.See(PrivateListed, admin, Invites));
        Assert.Equal(ListingAccessDecision.Granted, ListingVisibilityRules.RequestAccess(PrivateListed, ListingSight.Admin));
        Assert.Equal(ListingSight.Hidden, ListingVisibilityRules.See(PrivateListed with { IsWithdrawn = true, IsListed = false }, admin, Invites));
    }

    [Fact]
    public void FR481_a_withdrawn_listing_is_hidden_from_everyone_including_members()
    {
        var withdrawn = new ListingFacts(IsPublic: true, IsListed: false, IsWithdrawn: true, IsPublished: true);

        Assert.Equal(ListingSight.Hidden, ListingVisibilityRules.See(withdrawn, new ListingViewer(true, true, "ana@acme.test", true), Invites));
        Assert.Equal(ListingAccessDecision.NotFound, ListingVisibilityRules.RequestAccess(withdrawn, ListingSight.Hidden));
    }

    [Fact]
    public void FR485_a_user_pack_with_no_available_version_is_hidden()
    {
        var unpublished = new ListingFacts(IsPublic: true, IsListed: true, IsWithdrawn: false, IsPublished: false);

        Assert.Equal(ListingSight.Hidden, ListingVisibilityRules.See(unpublished, new ListingViewer(true, true, "ana@acme.test", true), Invites));
    }

    [Fact]
    public void FR483_an_invite_matches_only_once_the_email_is_verified()
    {
        Assert.Equal(ListingSight.Hidden, ListingVisibilityRules.See(PrivateListed, Account("ana@acme.test", false), Invites));
        Assert.Equal(ListingSight.Invited, ListingVisibilityRules.See(PrivateListed, Account("ana@acme.test", true), Invites));
    }

    [Fact]
    public void FR482_removing_an_address_hides_the_listing_at_once()
    {
        var ana = Account("ana@acme.test", true);

        Assert.Equal(ListingSight.Invited, ListingVisibilityRules.See(PrivateListed, ana, Invites));
        Assert.Equal(ListingSight.Hidden, ListingVisibilityRules.See(PrivateListed, ana, ["raj@acme.test"]));
    }

    [Fact]
    public void S4_108_one_normalisation_trim_and_invariant_lower_case_serves_matching_and_deduplication()
    {
        Assert.Equal("ana@acme.test", ListingVisibilityRules.NormalizeEmail("  Ana@ACME.test "));
        Assert.Equal(string.Empty, ListingVisibilityRules.NormalizeEmail(null));
        Assert.True(ListingVisibilityRules.EmailComparer.Equals("ÉVA@acme.test", " éva@acme.test"));
        Assert.Equal(
            ListingVisibilityRules.EmailComparer.GetHashCode("ÉVA@acme.test"),
            ListingVisibilityRules.EmailComparer.GetHashCode("éva@acme.test"));
        Assert.True(ListingVisibilityRules.EmailMatches("ÉVA@acme.test", "éva@acme.test"));
        Assert.Equal(["ÉVA@acme.test"], PackInviteRules.NewAddresses(["ÉVA@acme.test", "éva@acme.test"], []));
        Assert.Empty(PackInviteRules.NewAddresses(["ÉVA@acme.test"], ["éva@acme.test"]));
    }
}
