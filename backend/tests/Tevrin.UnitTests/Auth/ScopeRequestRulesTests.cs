using Tevrin.Platform.Domain.Access;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-470, §4.109, §4.110: the scope decision at the token endpoint. Client <c>c1</c> has active access to
/// <c>pack:acme-triage</c> only; <c>pack:secret-pack</c> is a private pack it can't see; <c>pack:nope</c> doesn't exist.
/// The client-authentication and grant-type rows are integration tests (AuthTokenEndpointTests).</summary>
public class ScopeRequestRulesTests
{
    private static readonly HashSet<string> Known = ["pack:acme-triage", "pack:coach", "pack:secret-pack"];

    private static readonly string[] C1Permissions = ["ept:token", "gt:client_credentials", "scp:pack:acme-triage"];

    private static bool C1May(params string[] scopes) => ScopeRequestRules.IsAllowed(scopes, Known, C1Permissions);

    [Fact]
    public void FR470_section_4_110_scope_pack_acme_triage_is_issued() =>
        Assert.True(C1May("pack:acme-triage"));

    [Fact]
    public void FR470_section_4_110_no_scope_is_issued_without_a_pack_scope() =>
        Assert.True(C1May());

    [Fact]
    public void FR470_section_4_110_one_scope_not_permitted_fails_the_whole_request() =>
        Assert.False(C1May("pack:acme-triage", "pack:coach"));

    [Fact]
    public void FR470_section_4_110_a_private_pack_the_client_cant_see_is_invalid_scope() =>
        Assert.False(C1May("pack:secret-pack"));

    [Fact]
    public void FR470_section_4_110_an_unknown_pack_is_invalid_scope() =>
        Assert.False(C1May("pack:nope"));

    [Fact]
    public void FR470_section_4_110_openid_is_invalid_scope() =>
        Assert.False(C1May("openid"));

    [Fact]
    public void FR470_a_permission_for_a_scope_that_no_longer_exists_grants_nothing() =>
        Assert.False(ScopeRequestRules.IsAllowed(["pack:gone"], Known, ["scp:pack:gone"]));

    [Fact]
    public void FR470_only_pack_scopes_are_issued_even_when_permitted() =>
        Assert.False(ScopeRequestRules.IsAllowed(["openid"], new HashSet<string> { "openid" }, ["scp:openid"]));

    [Theory]
    [InlineData("pack:acme-triage", true)]
    [InlineData("pack:", false)]
    [InlineData("pack", false)]
    [InlineData("openid", false)]
    [InlineData("PACK:acme", false)]
    public void FR470_section_4_109_a_pack_scope_is_pack_and_a_slug(string scope, bool expected) =>
        Assert.Equal(expected, ScopeRequestRules.IsPackScope(scope));

    [Fact]
    public void FR470_section_4_109_scope_and_permission_names() =>
        Assert.Equal(("pack:coach", "scp:pack:coach"), (ScopeRequestRules.PackScope("coach"), ScopeRequestRules.ScopePermission("pack:coach")));
}
