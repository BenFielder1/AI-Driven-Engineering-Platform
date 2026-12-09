using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.Platform.Domain.Access;

/// <summary>§4.109: the state of one app's grant for one pack (no grant at all is <c>null</c>).</summary>
public enum AccessState
{
    /// <summary>The grant is in force: the only state that carries the client's <c>scp:pack:&lt;slug&gt;</c> permission.</summary>
    Active = 0,

    /// <summary>The app's owner removed it; the app may request it again.</summary>
    Removed = 1,

    /// <summary>The pack's Owner (or an admin) blocked the app; its requests get 403 <c>ACCESS_BLOCKED</c>.</summary>
    Blocked = 2,

    /// <summary>It ended because the pack was withdrawn or the owner's email left the invite list; the app may request
    /// it again if §4.108 allows.</summary>
    Revoked = 3,
}

/// <summary>§4.109: what happens to a grant.</summary>
public enum AccessEvent
{
    /// <summary>The app's owner requests access (FR-486).</summary>
    Request = 0,

    /// <summary>The app's owner removes the grant (FR-487).</summary>
    OwnerRemoves = 1,

    /// <summary>The pack's Owner (or an admin) blocks the app (FR-487).</summary>
    PublisherBlocks = 2,

    /// <summary>The pack's Owner (or an admin) unblocks the app; it must request again (FR-487).</summary>
    PublisherUnblocks = 3,

    /// <summary>The pack is withdrawn, or the app owner's email left a private listing's invite list (FR-481, FR-482).</summary>
    Revoke = 4,
}

/// <summary>§4.109: the kind of a transition's outcome.</summary>
public enum AccessTransitionKind
{
    /// <summary>The grant moves to <see cref="AccessTransition.To"/>.</summary>
    Changed = 0,

    /// <summary>A repeat of what already holds (requesting an active grant, removing a removed one, blocking a blocked one):
    /// nothing changes, and the caller answers as if it had.</summary>
    Unchanged = 1,

    /// <summary>The app has no grant for the pack to act on: 404 <c>NOT_FOUND</c>.</summary>
    NotFound = 2,

    /// <summary>A request from a blocked app: 403 <c>ACCESS_BLOCKED</c>.</summary>
    Blocked = 3,

    /// <summary>§4.109 doesn't allow it from this state: 409 <c>CONFLICT</c>.</summary>
    Forbidden = 4,
}

/// <summary>§4.109: where a grant goes on an event; <see cref="To"/> is set for <see cref="AccessTransitionKind.Changed"/>
/// and <see cref="AccessTransitionKind.Unchanged"/>.</summary>
public sealed record AccessTransition(AccessTransitionKind Kind, AccessState? To)
{
    public bool IsAllowed => Kind is AccessTransitionKind.Changed or AccessTransitionKind.Unchanged;
}

/// <summary>FR-486: the outcome of an access request, in the order the checks run.</summary>
public enum AccessRequestOutcome
{
    /// <summary>The grant becomes <c>active</c> (new, or after <c>removed</c> or <c>revoked</c>): 201.</summary>
    Granted = 0,

    /// <summary>The grant is already <c>active</c>: a no-op, 200.</summary>
    AlreadyActive = 1,

    /// <summary>The app's owner may not see the listing (§4.108): 404 <c>NOT_FOUND</c>.</summary>
    NotFound = 2,

    /// <summary>The publisher blocked the app: 403 <c>ACCESS_BLOCKED</c>.</summary>
    Blocked = 3,

    /// <summary>The listing is <c>unlisted</c>: 409 <c>PACK_NOT_LISTED</c>.</summary>
    NotListed = 4,

    /// <summary>The app already holds 50 active grants: 409 <c>LIMIT_EXCEEDED</c>.</summary>
    LimitExceeded = 5,
}

/// <summary>§4.111 checks 4 and 6, as the consumer API (M103) applies them around its scope check (5).</summary>
public enum ConsumerAccessDecision
{
    /// <summary>The grant is active and the pack isn't withdrawn.</summary>
    Allowed = 0,

    /// <summary>Check 4: the app never had a grant for the pack: 404 <c>NOT_FOUND</c> (an unknown pack looks the same).</summary>
    NotFound = 1,

    /// <summary>Check 6: the grant isn't active, or the pack is withdrawn: 403 <c>ACCESS_REVOKED</c>.</summary>
    Revoked = 2,
}

/// <summary>
/// FR-486, FR-487, §4.109, §4.111 (1.0.0, M102): the access state machine and the access request rule, pure. A grant is per
/// (app, pack): <c>none → active</c> (request); <c>active → removed</c> (the app's owner); <c>removed → active</c> (request
/// again); <c>active | removed → blocked</c> (the pack's Owner or an admin); <c>blocked → removed</c> (unblock);
/// <c>active → revoked</c> (withdrawn, uninvited); <c>revoked → active</c> (request again, if §4.108 allows). Every other
/// pair is refused. Only <c>active</c> carries the client's scope permission (<see cref="CarriesScope"/>); the permission
/// and the grant change in one transaction (the services do that).
/// </summary>
public static class AppAccessRules
{
    /// <summary>The most active grants an app holds (FR-486).</summary>
    public const int MaxActiveGrants = 50;

    /// <summary>The limit <c>LIMIT_EXCEEDED</c> names in <c>reason</c> when an app holds 50 active grants.</summary>
    public const string GrantsLimit = "grants";

    /// <summary>§4.109: where a grant in <paramref name="from"/> (<c>null</c>: no grant) goes on <paramref name="event"/>.</summary>
    public static AccessTransition Next(AccessState? from, AccessEvent @event) => (from, @event) switch
    {
        (null, AccessEvent.Request) => Changed(AccessState.Active),
        (null, _) => new AccessTransition(AccessTransitionKind.NotFound, null),

        (AccessState.Active, AccessEvent.Request) => Unchanged(AccessState.Active),
        (AccessState.Active, AccessEvent.OwnerRemoves) => Changed(AccessState.Removed),
        (AccessState.Active, AccessEvent.PublisherBlocks) => Changed(AccessState.Blocked),
        (AccessState.Active, AccessEvent.Revoke) => Changed(AccessState.Revoked),

        (AccessState.Removed, AccessEvent.Request) => Changed(AccessState.Active),
        (AccessState.Removed, AccessEvent.OwnerRemoves) => Unchanged(AccessState.Removed),
        (AccessState.Removed, AccessEvent.PublisherBlocks) => Changed(AccessState.Blocked),

        (AccessState.Blocked, AccessEvent.Request) => new AccessTransition(AccessTransitionKind.Blocked, AccessState.Blocked),
        (AccessState.Blocked, AccessEvent.PublisherBlocks) => Unchanged(AccessState.Blocked),
        (AccessState.Blocked, AccessEvent.PublisherUnblocks) => Changed(AccessState.Removed),

        (AccessState.Revoked, AccessEvent.Request) => Changed(AccessState.Active),

        _ => new AccessTransition(AccessTransitionKind.Forbidden, null),
    };

    /// <summary>§4.109: only an <c>active</c> grant carries the client's <c>scp:pack:&lt;slug&gt;</c> permission.</summary>
    public static bool CarriesScope(AccessState? state) => state == AccessState.Active;

    /// <summary>
    /// FR-486, §4.108: an access request, checked in order: the listing hidden from the app's owner is 404 (even for an app
    /// with a grant, so a hidden pack doesn't leak); a blocked app 403; an active grant is a no-op (even while unlisted:
    /// existing access keeps working); an unlisted listing 409 <c>PACK_NOT_LISTED</c>; 50 other active grants 409
    /// <c>LIMIT_EXCEEDED</c>; otherwise granted.
    /// </summary>
    /// <param name="listing">§4.108's decision for the app's owner (<see cref="ListingVisibilityRules.RequestAccess"/>).</param>
    /// <param name="current">The app's grant for the pack, or <c>null</c>.</param>
    /// <param name="activeGrants">How many active grants the app holds now (for any pack).</param>
    public static AccessRequestOutcome Request(ListingAccessDecision listing, AccessState? current, int activeGrants)
    {
        if (listing == ListingAccessDecision.NotFound)
        {
            return AccessRequestOutcome.NotFound;
        }

        var next = Next(current, AccessEvent.Request);
        if (next.Kind == AccessTransitionKind.Blocked)
        {
            return AccessRequestOutcome.Blocked;
        }

        if (next.Kind == AccessTransitionKind.Unchanged)
        {
            return AccessRequestOutcome.AlreadyActive;
        }

        if (listing == ListingAccessDecision.NotListed)
        {
            return AccessRequestOutcome.NotListed;
        }

        return activeGrants >= MaxActiveGrants ? AccessRequestOutcome.LimitExceeded : AccessRequestOutcome.Granted;
    }

    /// <summary>§4.111 checks 4 and 6: whether an app with grant <paramref name="state"/> may use a pack right now: an active
    /// grant, a pack that isn't withdrawn, and a listing the app's owner may still see (§4.108; <paramref name="ownerSeesListing"/>),
    /// so an owner who loses sight loses access even if a revocation was missed. The consumer API runs its scope check (5)
    /// between the two refusals: <see cref="ConsumerAccessDecision.NotFound"/> first, then the scope, then
    /// <see cref="ConsumerAccessDecision.Revoked"/>.</summary>
    public static ConsumerAccessDecision Consumer(AccessState? state, bool packWithdrawn, bool ownerSeesListing) =>
        state is null ? ConsumerAccessDecision.NotFound
        : state == AccessState.Active && !packWithdrawn && ownerSeesListing ? ConsumerAccessDecision.Allowed
        : ConsumerAccessDecision.Revoked;

    /// <summary>The error a refused request answers with, or <c>null</c> when it succeeds.</summary>
    public static DomainError? Error(AccessRequestOutcome outcome) => outcome switch
    {
        AccessRequestOutcome.NotFound => NotFound(),
        AccessRequestOutcome.Blocked => new DomainError(EngineErrorCodes.AccessBlocked, "The publisher has blocked this app."),
        AccessRequestOutcome.NotListed => new DomainError(EngineErrorCodes.PackNotListed, "This workflow isn't accepting new apps."),
        AccessRequestOutcome.LimitExceeded => new DomainError(
            EngineErrorCodes.LimitExceeded, $"An app can have access to at most {MaxActiveGrants} workflows.")
        { Reason = GrantsLimit },
        _ => null,
    };

    /// <summary>The error a refused transition answers with (404, 403 or 409), or <c>null</c> when it is allowed.</summary>
    public static DomainError? Error(AccessTransition transition, AccessEvent @event)
    {
        ArgumentNullException.ThrowIfNull(transition);
        return transition.Kind switch
        {
            AccessTransitionKind.NotFound => new DomainError(EngineErrorCodes.NotFound, "This app has no access to that workflow."),
            AccessTransitionKind.Blocked => Error(AccessRequestOutcome.Blocked),
            AccessTransitionKind.Forbidden => new DomainError(EngineErrorCodes.Conflict, ForbiddenMessage(@event)),
            _ => null,
        };
    }

    private static DomainError NotFound() => new(EngineErrorCodes.NotFound, "The workflow was not found.");

    private static string ForbiddenMessage(AccessEvent @event) => @event switch
    {
        AccessEvent.OwnerRemoves => "Only active access can be removed.",
        AccessEvent.PublisherBlocks => "Access that was revoked can't be blocked. The app has no access to the workflow.",
        AccessEvent.PublisherUnblocks => "The app isn't blocked.",
        _ => "Only active access can be revoked.",
    };

    private static AccessTransition Changed(AccessState to) => new(AccessTransitionKind.Changed, to);

    private static AccessTransition Unchanged(AccessState to) => new(AccessTransitionKind.Unchanged, to);
}
