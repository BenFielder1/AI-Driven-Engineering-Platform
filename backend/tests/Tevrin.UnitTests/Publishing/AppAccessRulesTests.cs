using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Platform.Access;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.UnitTests.Publishing;

/// <summary>
/// FR-486, FR-487, §4.109, §4.111 (1.0.0, M102): the access state machine (every allowed and forbidden transition, from no
/// grant and each of the four states, on each of the five events), which states carry the scope, the access request rule
/// with §4.108's rows, and the consumer API's checks 4 and 6.
/// </summary>
public sealed class AppAccessRulesTests
{
    private const AccessTransitionKind Changed = AccessTransitionKind.Changed;
    private const AccessTransitionKind Unchanged = AccessTransitionKind.Unchanged;
    private const AccessTransitionKind NotFound = AccessTransitionKind.NotFound;
    private const AccessTransitionKind Blocked = AccessTransitionKind.Blocked;
    private const AccessTransitionKind Forbidden = AccessTransitionKind.Forbidden;

    /// <summary>§4.109: (from, event) → (kind, to). <c>null</c> from is "none"; every one of the 25 pairs is listed.</summary>
    public static TheoryData<AccessState?, AccessEvent, AccessTransitionKind, AccessState?> S4_109_Transitions => new()
    {
        // none
        { null, AccessEvent.Request, Changed, AccessState.Active },
        { null, AccessEvent.OwnerRemoves, NotFound, null },
        { null, AccessEvent.PublisherBlocks, NotFound, null },
        { null, AccessEvent.PublisherUnblocks, NotFound, null },
        { null, AccessEvent.Revoke, NotFound, null },

        // active
        { AccessState.Active, AccessEvent.Request, Unchanged, AccessState.Active },
        { AccessState.Active, AccessEvent.OwnerRemoves, Changed, AccessState.Removed },
        { AccessState.Active, AccessEvent.PublisherBlocks, Changed, AccessState.Blocked },
        { AccessState.Active, AccessEvent.PublisherUnblocks, Forbidden, null },
        { AccessState.Active, AccessEvent.Revoke, Changed, AccessState.Revoked },

        // removed
        { AccessState.Removed, AccessEvent.Request, Changed, AccessState.Active },
        { AccessState.Removed, AccessEvent.OwnerRemoves, Unchanged, AccessState.Removed },
        { AccessState.Removed, AccessEvent.PublisherBlocks, Changed, AccessState.Blocked },
        { AccessState.Removed, AccessEvent.PublisherUnblocks, Forbidden, null },
        { AccessState.Removed, AccessEvent.Revoke, Forbidden, null },

        // blocked
        { AccessState.Blocked, AccessEvent.Request, Blocked, AccessState.Blocked },
        { AccessState.Blocked, AccessEvent.OwnerRemoves, Forbidden, null },
        { AccessState.Blocked, AccessEvent.PublisherBlocks, Unchanged, AccessState.Blocked },
        { AccessState.Blocked, AccessEvent.PublisherUnblocks, Changed, AccessState.Removed },
        { AccessState.Blocked, AccessEvent.Revoke, Forbidden, null },

        // revoked
        { AccessState.Revoked, AccessEvent.Request, Changed, AccessState.Active },
        { AccessState.Revoked, AccessEvent.OwnerRemoves, Forbidden, null },
        { AccessState.Revoked, AccessEvent.PublisherBlocks, Forbidden, null },
        { AccessState.Revoked, AccessEvent.PublisherUnblocks, Forbidden, null },
        { AccessState.Revoked, AccessEvent.Revoke, Forbidden, null },
    };

    [Theory]
    [MemberData(nameof(S4_109_Transitions))]
    public void FR487_S4_109_every_allowed_and_forbidden_transition(AccessState? from, AccessEvent @event, AccessTransitionKind kind, AccessState? to)
    {
        var next = AppAccessRules.Next(from, @event);

        Assert.Equal((kind, to), (next.Kind, next.To));
        Assert.Equal(kind is Changed or Unchanged, next.IsAllowed);
    }

    [Fact]
    public void FR487_S4_109_the_table_covers_every_state_and_event()
    {
        var rows = S4_109_Transitions.Select(r => (r.Data.Item1, r.Data.Item2)).ToHashSet();
        var states = new AccessState?[] { null }.Concat(Enum.GetValues<AccessState>().Cast<AccessState?>());

        Assert.Equal(25, rows.Count);
        Assert.All(states.SelectMany(s => Enum.GetValues<AccessEvent>().Select(e => (s, e))), pair => Assert.Contains(pair, rows));
    }

    [Theory]
    [InlineData(AccessEvent.OwnerRemoves)]
    [InlineData(AccessEvent.PublisherBlocks)]
    [InlineData(AccessEvent.PublisherUnblocks)]
    [InlineData(AccessEvent.Revoke)]
    public void FR487_a_refused_transition_answers_404_403_or_409(AccessEvent @event)
    {
        Assert.Equal(ErrorCodes.NotFound, AppAccessRules.Error(AppAccessRules.Next(null, @event), @event)!.Code);
        Assert.Equal(ErrorCodes.Conflict, AppAccessRules.Error(AppAccessRules.Next(AccessState.Revoked, @event), @event)!.Code);
        Assert.Equal(ErrorCodes.AccessBlocked, AppAccessRules.Error(AppAccessRules.Next(AccessState.Blocked, AccessEvent.Request), AccessEvent.Request)!.Code);
        Assert.Null(AppAccessRules.Error(AppAccessRules.Next(AccessState.Active, AccessEvent.Request), AccessEvent.Request));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(AccessState.Active, true)]
    [InlineData(AccessState.Removed, false)]
    [InlineData(AccessState.Blocked, false)]
    [InlineData(AccessState.Revoked, false)]
    public void FR487_S4_109_only_active_carries_the_scope_permission(AccessState? state, bool carries) =>
        Assert.Equal(carries, AppAccessRules.CarriesScope(state));

    /// <summary>§4.109's table: from, event, to, whether a token for the scope is issued, and the consumer API's answer.</summary>
    public static TheoryData<AccessState?, AccessEvent, AccessState, bool, ConsumerAccessDecision> S4_109_Table => new()
    {
        { null, AccessEvent.Request, AccessState.Active, true, ConsumerAccessDecision.Allowed },
        { AccessState.Active, AccessEvent.OwnerRemoves, AccessState.Removed, false, ConsumerAccessDecision.Revoked },
        { AccessState.Active, AccessEvent.PublisherBlocks, AccessState.Blocked, false, ConsumerAccessDecision.Revoked },
        { AccessState.Active, AccessEvent.Revoke, AccessState.Revoked, false, ConsumerAccessDecision.Revoked },
    };

    [Theory]
    [MemberData(nameof(S4_109_Table))]
    public void FR487_S4_109_each_row_of_the_table_issues_the_token_and_answers_the_consumer_api_as_listed(
        AccessState? from, AccessEvent @event, AccessState to, bool tokenIssued, ConsumerAccessDecision consumer)
    {
        var next = AppAccessRules.Next(from, @event);

        Assert.Equal(to, next.To);
        Assert.Equal(tokenIssued, AppAccessRules.CarriesScope(next.To));
        Assert.Equal(consumer, AppAccessRules.Consumer(next.To, packWithdrawn: false, ownerSeesListing: true));
    }

    [Fact]
    public void FR486_S4_109_a_blocked_app_requesting_stays_blocked_and_gets_ACCESS_BLOCKED()
    {
        var outcome = AppAccessRules.Request(ListingAccessDecision.Granted, AccessState.Blocked, activeGrants: 0);

        Assert.Equal(AccessRequestOutcome.Blocked, outcome);
        Assert.Equal(ErrorCodes.AccessBlocked, AppAccessRules.Error(outcome)!.Code);
        Assert.Equal(403, ErrorCodes.StatusCodeFor(ErrorCodes.AccessBlocked));
    }

    public static TheoryData<string, ListingAccessDecision, AccessState?, int, AccessRequestOutcome> FR486_Requests => new()
    {
        { "§4.108 ana, invited and verified: granted", ListingAccessDecision.Granted, null, 0, AccessRequestOutcome.Granted },
        { "§4.108 raj, not verified: 404", ListingAccessDecision.NotFound, null, 0, AccessRequestOutcome.NotFound },
        { "§4.108 ana, listing unlisted: 409 PACK_NOT_LISTED", ListingAccessDecision.NotListed, null, 0, AccessRequestOutcome.NotListed },
        { "repeat of an active grant: a no-op", ListingAccessDecision.Granted, AccessState.Active, 50, AccessRequestOutcome.AlreadyActive },
        { "an active grant while unlisted keeps working: a no-op", ListingAccessDecision.NotListed, AccessState.Active, 1, AccessRequestOutcome.AlreadyActive },
        { "hidden wins over a grant: 404", ListingAccessDecision.NotFound, AccessState.Active, 1, AccessRequestOutcome.NotFound },
        { "hidden wins over a block: 404", ListingAccessDecision.NotFound, AccessState.Blocked, 0, AccessRequestOutcome.NotFound },
        { "blocked and unlisted: 403", ListingAccessDecision.NotListed, AccessState.Blocked, 0, AccessRequestOutcome.Blocked },
        { "removed, requested again", ListingAccessDecision.Granted, AccessState.Removed, 3, AccessRequestOutcome.Granted },
        { "revoked, requested again where §4.108 allows", ListingAccessDecision.Granted, AccessState.Revoked, 3, AccessRequestOutcome.Granted },
        { "the 50th grant", ListingAccessDecision.Granted, null, 49, AccessRequestOutcome.Granted },
        { "a 51st grant: 409 LIMIT_EXCEEDED", ListingAccessDecision.Granted, null, 50, AccessRequestOutcome.LimitExceeded },
        { "removed, past the limit", ListingAccessDecision.Granted, AccessState.Removed, 50, AccessRequestOutcome.LimitExceeded },
    };

    [Theory]
    [MemberData(nameof(FR486_Requests))]
    public void FR486_an_access_request_is_granted_or_refused_in_order(
        string row, ListingAccessDecision listing, AccessState? current, int activeGrants, AccessRequestOutcome expected) =>
        Assert.True(expected == AppAccessRules.Request(listing, current, activeGrants), row);

    [Fact]
    public void FR486_S4_108_the_table_rows_through_the_visibility_rule_and_the_request_rule()
    {
        string[] invites = ["Ana@Acme.test", "raj@acme.test"];
        var listed = new ListingFacts(IsPublic: false, IsListed: true, IsWithdrawn: false, IsPublished: true);

        AccessRequestOutcome RequestAs(ListingViewer viewer, ListingFacts facts) =>
            AppAccessRules.Request(ListingVisibilityRules.RequestAccess(facts, ListingVisibilityRules.See(facts, viewer, invites)), null, 0);

        Assert.Equal(AccessRequestOutcome.Granted, RequestAs(new(false, false, "ana@acme.test", true), listed));
        Assert.Equal(AccessRequestOutcome.NotFound, RequestAs(new(false, false, "raj@acme.test", false), listed));
        Assert.Equal(AccessRequestOutcome.NotFound, RequestAs(new(false, false, "raj+dev@acme.test", true), listed));
        Assert.Equal(AccessRequestOutcome.NotFound, RequestAs(new(false, false, "eve@other.test", true), listed));
        Assert.Equal(AccessRequestOutcome.Granted, RequestAs(new(false, true, "viewer@else.test", false), listed));
        Assert.Equal(AccessRequestOutcome.NotListed, RequestAs(new(false, false, "ana@acme.test", true), listed with { IsListed = false }));
    }

    [Fact]
    public void FR486_refusals_carry_their_codes_and_statuses()
    {
        Assert.Equal((ErrorCodes.NotFound, 404), CodeAndStatus(AccessRequestOutcome.NotFound));
        Assert.Equal((ErrorCodes.AccessBlocked, 403), CodeAndStatus(AccessRequestOutcome.Blocked));
        Assert.Equal((ErrorCodes.PackNotListed, 409), CodeAndStatus(AccessRequestOutcome.NotListed));
        Assert.Equal((ErrorCodes.LimitExceeded, 409), CodeAndStatus(AccessRequestOutcome.LimitExceeded));
        Assert.Equal(AppAccessRules.GrantsLimit, AppAccessRules.Error(AccessRequestOutcome.LimitExceeded)!.Reason);
        Assert.Null(AppAccessRules.Error(AccessRequestOutcome.Granted));
        Assert.Null(AppAccessRules.Error(AccessRequestOutcome.AlreadyActive));
        Assert.Equal(403, ErrorCodes.StatusCodeFor(ErrorCodes.AccessRevoked));

        static (string, int?) CodeAndStatus(AccessRequestOutcome outcome)
        {
            var code = AppAccessRules.Error(outcome)!.Code;
            return (code, ErrorCodes.StatusCodeFor(code));
        }
    }

    [Theory]
    [InlineData(null, false, true, ConsumerAccessDecision.NotFound)]
    [InlineData(null, true, false, ConsumerAccessDecision.NotFound)]
    [InlineData(AccessState.Active, false, true, ConsumerAccessDecision.Allowed)]
    [InlineData(AccessState.Active, true, true, ConsumerAccessDecision.Revoked)]
    [InlineData(AccessState.Active, false, false, ConsumerAccessDecision.Revoked)]
    [InlineData(AccessState.Removed, false, true, ConsumerAccessDecision.Revoked)]
    [InlineData(AccessState.Blocked, false, true, ConsumerAccessDecision.Revoked)]
    [InlineData(AccessState.Revoked, false, true, ConsumerAccessDecision.Revoked)]
    public void FR487_S4_111_checks_4_and_6_never_granted_is_404_and_ended_withdrawn_or_unseen_is_ACCESS_REVOKED(
        AccessState? state, bool withdrawn, bool ownerSees, ConsumerAccessDecision expected)
    {
        Assert.Equal(expected, AppAccessRules.Consumer(state, withdrawn, ownerSees));
        Assert.Equal(expected == ConsumerAccessDecision.Allowed, new AppAccessStatus(state, withdrawn, ownerSees).IsActive);
    }

    [Fact]
    public void FR486_S4_108_turning_a_listing_private_hides_it_from_an_uninvited_owner_but_not_an_invited_verified_one()
    {
        string[] invites = ["ana@acme.test"];
        var listed = new ListingFacts(IsPublic: true, IsListed: true, IsWithdrawn: false, IsPublished: true);
        var madePrivate = listed with { IsPublic = false };
        var ana = new ListingViewer(false, false, "Ana@Acme.test", true);
        var eve = new ListingViewer(false, false, "eve@other.test", true);

        Assert.NotEqual(ListingSight.Hidden, ListingVisibilityRules.See(listed, eve, invites));
        Assert.Equal(ListingSight.Hidden, ListingVisibilityRules.See(madePrivate, eve, invites));
        Assert.NotEqual(ListingSight.Hidden, ListingVisibilityRules.See(madePrivate, ana, invites));

        // The consumer check (defence in depth) refuses eve's still-active grant; ana's is unaffected.
        Assert.Equal(ConsumerAccessDecision.Revoked, AppAccessRules.Consumer(AccessState.Active, false, ListingVisibilityRules.See(madePrivate, eve, invites) != ListingSight.Hidden));
        Assert.Equal(ConsumerAccessDecision.Allowed, AppAccessRules.Consumer(AccessState.Active, false, ListingVisibilityRules.See(madePrivate, ana, invites) != ListingSight.Hidden));
    }

    [Fact]
    public void FR487_the_stored_and_rule_states_name_the_same_values()
    {
        Assert.Equal(Enum.GetNames<AppPackAccessState>(), Enum.GetNames<AccessState>());
        Assert.All(Enum.GetValues<AppPackAccessState>(), s => Assert.Equal(s, s.ToRules().ToStored()));
    }
}
