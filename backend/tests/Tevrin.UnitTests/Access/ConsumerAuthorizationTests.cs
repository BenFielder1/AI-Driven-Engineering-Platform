using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.UnitTests.Access;

/// <summary>
/// FR-490, FR-495, §4.111 (1.0.0, M103): the consumer API's authorisation, one test per row of the table and of its
/// examples (app <c>c1</c> with active access to <c>pack:acme-triage</c> only; run <c>r1</c> is <c>c1</c>'s, run <c>r9</c>
/// another app's), plus the order the checks run in and D-1.0.0-62's loss of sight.
/// </summary>
public class ConsumerAuthorizationTests
{
    private const string Slug = "acme-triage";
    private const string Scope = "pack:acme-triage";

    /// <summary>A request of app <c>c1</c> on <c>acme-triage</c> that every check passes.</summary>
    private static ConsumerRequestFacts Allowed(params string[] scopes) => new(
        ConsumerTokenState.Valid,
        ConsumerAppState.Enabled,
        Slug,
        RunInAppWorkspace: null,
        TokenScopes: scopes.Length == 0 ? [Scope] : scopes,
        Grant: AccessState.Active,
        PackWithdrawn: false,
        OwnerSeesListing: true);

    private static void AssertRefused(ConsumerDecision decision, int status, string errorCode, string? challenge)
    {
        Assert.False(decision.IsAllowed);
        Assert.Equal((status, errorCode, challenge), (decision.Status, decision.ErrorCode, decision.WwwAuthenticate));
    }

    // The table.

    [Fact]
    public void FR490_S4_111_row_1_an_invalid_token_is_401_UNAUTHENTICATED_with_invalid_token() =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { Token = ConsumerTokenState.Invalid }),
            401, EngineErrorCodes.Unauthenticated, "Bearer error=\"invalid_token\"");

    [Fact]
    public void FR490_FR495_S4_111_row_1_no_token_at_all_is_401_with_a_bare_Bearer_challenge() =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { Token = ConsumerTokenState.Missing }),
            401, EngineErrorCodes.Unauthenticated, "Bearer");

    [Theory]
    [InlineData(ConsumerAppState.Disabled)]
    [InlineData(ConsumerAppState.Missing)]
    public void FR490_S4_111_row_2_a_disabled_or_deleted_app_is_403_APP_DISABLED(ConsumerAppState app) =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { App = app }),
            403, EngineErrorCodes.AppDisabled, "Bearer error=\"invalid_token\"");

    [Fact]
    public void FR490_S4_111_row_3_a_run_outside_the_apps_workspaces_is_404() =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { Slug = null, RunInAppWorkspace = false }),
            404, EngineErrorCodes.NotFound, null);

    [Fact]
    public void FR490_S4_111_row_4_a_pack_the_app_never_had_a_grant_for_is_404_like_an_unknown_pack()
    {
        AssertRefused(ConsumerAuthorization.Decide(Allowed() with { Grant = null }), 404, EngineErrorCodes.NotFound, null);
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { Slug = "nope", Grant = null, OwnerSeesListing = false }),
            404, EngineErrorCodes.NotFound, null);
    }

    [Fact]
    public void FR490_S4_111_row_5_a_token_without_the_packs_scope_is_403_INSUFFICIENT_SCOPE_naming_it() =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed("pack:coach")),
            403, EngineErrorCodes.InsufficientScope, "Bearer error=\"insufficient_scope\", scope=\"pack:acme-triage\"");

    [Theory]
    [InlineData(AccessState.Removed, false, true)]
    [InlineData(AccessState.Blocked, false, true)]
    [InlineData(AccessState.Revoked, false, true)]
    [InlineData(AccessState.Active, true, true)]
    public void FR490_S4_111_row_6_a_grant_that_isnt_active_or_a_withdrawn_pack_is_403_ACCESS_REVOKED(AccessState grant, bool withdrawn, bool sees) =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { Grant = grant, PackWithdrawn = withdrawn, OwnerSeesListing = sees }),
            403, EngineErrorCodes.AccessRevoked, "Bearer error=\"insufficient_scope\", scope=\"pack:acme-triage\"");

    [Fact]
    public void FR490_D_1_0_0_62_an_owner_who_can_no_longer_see_the_listing_is_403_ACCESS_REVOKED() =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { OwnerSeesListing = false }),
            403, EngineErrorCodes.AccessRevoked, "Bearer error=\"insufficient_scope\", scope=\"pack:acme-triage\"");

    [Fact]
    public void FR490_S4_111_list_workflows_needs_only_checks_1_and_2()
    {
        var list = new ConsumerRequestFacts(ConsumerTokenState.Valid, ConsumerAppState.Enabled);

        Assert.True(ConsumerAuthorization.Decide(list).IsAllowed);
        AssertRefused(ConsumerAuthorization.Decide(list with { App = ConsumerAppState.Disabled }), 403, EngineErrorCodes.AppDisabled, "Bearer error=\"invalid_token\"");
    }

    // The order: the first check that fails decides.

    [Fact]
    public void FR490_S4_111_the_token_is_checked_before_the_app()
    {
        var facts = Allowed() with { Token = ConsumerTokenState.Invalid, App = ConsumerAppState.Disabled, Grant = null };

        Assert.Equal(EngineErrorCodes.Unauthenticated, ConsumerAuthorization.Decide(facts).ErrorCode);
    }

    [Fact]
    public void FR490_S4_111_the_app_is_checked_before_the_run_and_the_grant() =>
        Assert.Equal(
            EngineErrorCodes.AppDisabled,
            ConsumerAuthorization.Decide(Allowed() with { App = ConsumerAppState.Disabled, RunInAppWorkspace = false, Grant = null }).ErrorCode);

    [Fact]
    public void FR490_S4_111_a_missing_grant_is_404_before_the_scope_so_an_unseen_pack_doesnt_leak() =>
        Assert.Equal(EngineErrorCodes.NotFound, ConsumerAuthorization.Decide(Allowed("pack:coach") with { Grant = null }).ErrorCode);

    [Fact]
    public void FR490_S4_111_the_scope_is_checked_before_the_grants_state() =>
        Assert.Equal(
            EngineErrorCodes.InsufficientScope,
            ConsumerAuthorization.Decide(Allowed("pack:coach") with { Grant = AccessState.Blocked }).ErrorCode);

    // The examples.

    [Fact]
    public void FR490_S4_111_example_starting_a_run_with_the_scope_is_allowed() =>
        Assert.Same(ConsumerDecision.Allowed, ConsumerAuthorization.Decide(Allowed()));

    [Fact]
    public void FR490_S4_111_example_the_same_call_with_no_scope_is_403_INSUFFICIENT_SCOPE() =>
        Assert.Equal(
            EngineErrorCodes.InsufficientScope,
            ConsumerAuthorization.Decide(Allowed() with { TokenScopes = [] }).ErrorCode);

    [Fact]
    public void FR490_S4_111_example_coach_with_an_acme_triage_token_is_404_never_granted() =>
        AssertRefused(
            ConsumerAuthorization.Decide(Allowed() with { Slug = "coach", Grant = null }),
            404, EngineErrorCodes.NotFound, null);

    [Fact]
    public void FR490_S4_111_example_another_apps_run_r9_is_404() =>
        AssertRefused(
            ConsumerAuthorization.Decide(new ConsumerRequestFacts(ConsumerTokenState.Valid, ConsumerAppState.Enabled, RunInAppWorkspace: false, TokenScopes: [Scope])),
            404, EngineErrorCodes.NotFound, null);

    [Fact]
    public void FR490_S4_111_example_reading_r1_after_the_publisher_blocks_c1_is_403_ACCESS_REVOKED_with_the_token_unexpired()
    {
        var read = Allowed() with { RunInAppWorkspace = true, Grant = AccessState.Blocked };

        AssertRefused(ConsumerAuthorization.Decide(read), 403, EngineErrorCodes.AccessRevoked, "Bearer error=\"insufficient_scope\", scope=\"pack:acme-triage\"");
        Assert.True(ConsumerAuthorization.Decide(read with { Grant = AccessState.Active }).IsAllowed);
    }

    [Fact]
    public void FR490_S4_111_example_an_expired_token_or_one_for_another_issuer_or_audience_is_401() =>
        // OpenIddict Validation rejects all three before the decision: they reach it as an invalid token.
        Assert.Equal(
            (401, EngineErrorCodes.Unauthenticated),
            (ConsumerAuthorization.Decide(Allowed() with { Token = ConsumerTokenState.Invalid }).Status,
             ConsumerAuthorization.Decide(Allowed() with { Token = ConsumerTokenState.Invalid }).ErrorCode));
}
