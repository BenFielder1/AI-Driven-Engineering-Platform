using Tevrin.Domain.Common;
using Tevrin.Domain.Deployments;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Domain.Notifications;

/// <summary>Who receives an in-app notification of a project (FR-47).</summary>
public enum RecipientScope
{
    /// <summary>The project's Owners: they decide gates, approve artifacts and act on failures.</summary>
    Owners = 0,

    /// <summary>Every member (Owner, Contributor, Viewer): outcomes everyone on the project wants to know about.</summary>
    AllMembers = 1,

    /// <summary>
    /// FR-92: one user — the owner of the connection the event names (<c>userId</c> in its payload). Personal: in-app and
    /// email to the user's account address only, never a project channel.
    /// </summary>
    ConnectionOwner = 2,

    /// <summary>
    /// FR-193: the project's Owners and the user the event names (the importer of a failed tracker import), if they are still a
    /// member. Project channels receive it as for <see cref="Owners"/>.
    /// </summary>
    OwnersAndUser = 3,
}

/// <summary>
/// Payload of a <c>notification</c> job (FR-47, FR-15): the logical notification <c>&lt;type&gt;:&lt;sourceId&gt;</c> of a
/// project. The source is the gate for gate notifications (required, reminder, overdue) and the audit event otherwise.
/// </summary>
/// <remarks><see cref="ProjectId"/> is <c>null</c> only for personal notifications of events outside any project (a GitHub
/// connection marked invalid, FR-92).</remarks>
public sealed record NotificationJobPayload(Guid? ProjectId, NotificationType Type, Guid SourceId);

/// <summary>FR-47, FR-15, §2: which events notify, whom, through which channel subscription, and under which key.</summary>
public static class NotificationRules
{
    /// <summary>The <c>component</c> of a <c>DEPLOYMENT_FAILED</c> event about production migrations, which have no deployment row.</summary>
    public const string MigrationsComponent = "migrations";

    /// <summary>FR-165: the <see cref="NotificationFacts.Reason"/> of a <c>connection_invalid</c> that warns of an expiry (<c>CONNECTION_EXPIRING</c>).</summary>
    public const string ConnectionExpiringReason = "expiring";

    /// <summary>FR-193: the <see cref="NotificationFacts.Reason"/> of a <c>stack_profile_ready</c> raised by a failed Stack Analyst (or, FR-645, Stack Advisor) run.</summary>
    public const string StackProfileRunFailedReason = "run_failed";

    private static readonly string StackProfileArtifact = SdlcArtifacts.StackProfile;
    private static readonly string StackAnalystAgent = SdlcAgents.StackAnalyst;

    /// <summary>The notification an audit event raises, or <c>null</c> when it raises none.</summary>
    public static NotificationType? ForEvent(string eventType) => ForEvent(eventType, agent: null, artifactType: null);

    /// <summary>
    /// The notification an audit event raises, given the <c>agent</c> and artifact <c>type</c> its payload names (both wire values,
    /// <c>null</c> when absent). FR-193: a <c>stack_profile</c> draft (agent-written or a person's edit, so one per draft) and a failed
    /// Stack Analyst run raise <c>stack_profile_ready</c> in place of <c>artifact_ready</c> and <c>run_failed</c>; the
    /// <c>STACK_PROFILE_CREATED</c> written with the agent's draft raises nothing more.
    /// </summary>
    public static NotificationType? ForEvent(string eventType, string? agent, string? artifactType) => eventType switch
    {
        EventTypes.ArtifactCreated or EventTypes.ArtifactRestored when artifactType == StackProfileArtifact => NotificationType.StackProfileReady,
        EventTypes.RunFailed when agent == StackAnalystAgent || agent == SdlcAgents.StackAdvisor => NotificationType.StackProfileReady,
        EventTypes.TrackerImportFailed => NotificationType.TrackerImportFailed,
        EventTypes.ConnectionExpiring => NotificationType.ConnectionInvalid,
        EventTypes.GateCreated => NotificationType.GateRequired,
        EventTypes.GateOverdue => NotificationType.GateOverdue,
        EventTypes.ArtifactCreated or EventTypes.ArtifactRestored => NotificationType.ArtifactReady,
        EventTypes.StepBlocked => NotificationType.StepBlocked,
        EventTypes.RunFailed => NotificationType.RunFailed,
        EventTypes.BudgetExceeded => NotificationType.BudgetExceeded,
        EventTypes.ReviewCompleted => NotificationType.ReviewCompleted,
        EventTypes.ReleaseCompleted => NotificationType.ReleaseCompleted,
        EventTypes.ReleaseFailed => NotificationType.ReleaseFailed,
        EventTypes.ReleaseAwaitingMerge => NotificationType.ReleaseAwaitingMerge,
        EventTypes.RollbackCompleted => NotificationType.Rollback,
        EventTypes.DeploymentFailed => NotificationType.DeploymentFailed,
        EventTypes.DeploymentPreviewReady => NotificationType.PreviewReady,
        EventTypes.ConnectionInvalid => NotificationType.ConnectionInvalid,
        EventTypes.LlmBindingCleared => NotificationType.LlmBindingCleared,
        EventTypes.GitBindingCleared => NotificationType.GitBindingCleared,
        EventTypes.DatabaseProvisioningFailed => NotificationType.DatabaseProvisioningFailed,
        EventTypes.DatabaseExpiring => NotificationType.DatabaseExpiring,
        EventTypes.MigrationRunFailed => NotificationType.MigrationFailed,
        EventTypes.DeploymentTargetFailed => NotificationType.DeploymentTargetAttention,
        _ => null,
    };

    /// <summary>
    /// FR-155: whether an event that maps to a type (<see cref="ForEvent(string, string, string)"/>) really notifies. A failed target only tells
    /// Owners when the platform lost Git access or the token is invalid (a refused setup shows on the card its Owner is
    /// looking at). A failed migration tells them once, as <c>migration_failed</c>: the <c>DEPLOYMENT_FAILED</c> written for
    /// the same failure stays in the audit trail without a second notification.
    /// </summary>
    public static bool Notifies(NotificationFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return facts.Type switch
        {
            NotificationType.DeploymentTargetAttention => DeploymentTargetFailureReasons.NeedsOwner(facts.Reason),
            NotificationType.DeploymentFailed => facts.Component != MigrationsComponent && facts.ErrorCode != ErrorCodes.MigrationFailed,
            _ => true,
        };
    }

    /// <summary>Gate notifications are keyed by the gate (one per gate), the others by the event that raised them.</summary>
    public static bool IsAboutGate(NotificationType type) =>
        type is NotificationType.GateRequired or NotificationType.GateReminder or NotificationType.GateOverdue;

    /// <summary>
    /// Recipients: Owners for what needs an Owner's action (gates, drafts to approve, blocked steps, failed runs, budget,
    /// failed releases, releases awaiting a merge, failed deployments, cleared LLM and Git bindings, failed or expiring
    /// databases, failed migrations, deployment targets that need attention); every member for outcomes
    /// (review completed, release completed, rollback, preview ready); the connection's owner alone for an invalid connection.
    /// </summary>
    public static RecipientScope Recipients(NotificationType type) => type switch
    {
        NotificationType.ReviewCompleted or NotificationType.ReleaseCompleted or NotificationType.Rollback
            or NotificationType.PreviewReady => RecipientScope.AllMembers,
        NotificationType.ConnectionInvalid => RecipientScope.ConnectionOwner,
        NotificationType.TrackerImportFailed => RecipientScope.OwnersAndUser,
        _ => RecipientScope.Owners,
    };

    /// <summary>
    /// The payload field naming the one extra recipient (<see cref="RecipientScope.ConnectionOwner"/>: <c>userId</c>;
    /// <see cref="RecipientScope.OwnersAndUser"/>: <c>importedBy</c>), or <c>null</c> when the type has none.
    /// </summary>
    public static string? RecipientField(NotificationType type) => Recipients(type) switch
    {
        RecipientScope.ConnectionOwner => "userId",
        RecipientScope.OwnersAndUser => "importedBy",
        _ => null,
    };

    /// <summary>FR-92: personal notifications go to one user (in-app and their account email), never to project channels.</summary>
    public static bool IsPersonal(NotificationType type) => Recipients(type) == RecipientScope.ConnectionOwner;

    /// <summary>
    /// The channel event (a project channel's <c>events</c> entry) that subscribes to <paramref name="type"/>, or <c>null</c>
    /// for personal types, which no project channel receives. Channels have no separate reminder event: a gate reminder
    /// goes to the channels subscribed to <c>gate_required</c>.
    /// </summary>
    public static string? ChannelEvent(NotificationType type) =>
        IsPersonal(type) ? null
        : type == NotificationType.GateReminder ? NotificationType.GateRequired.ToWire()
        : type.ToWire();

    /// <summary>
    /// Whether a project channel subscribed to <paramref name="events"/> receives <paramref name="type"/>. FR-155: a channel
    /// subscribed to <c>deployment_failed</c> also receives <c>migration_failed</c>, because migration failures used to reach
    /// it under that name. A notification is delivered once per channel however many of its events match.
    /// </summary>
    public static bool ChannelReceives(NotificationType type, IEnumerable<string> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (ChannelEvent(type) is not { } channelEvent)
        {
            return false;
        }

        return events.Any(e => e == channelEvent || (type == NotificationType.MigrationFailed && e == NotificationType.DeploymentFailed.ToWire()));
    }

    /// <summary>The event types a project channel can subscribe to: every type but the reminder (it follows <c>gate_required</c>) and personal ones.</summary>
    public static IReadOnlyList<NotificationType> ChannelTypes { get; } =
        [.. Enum.GetValues<NotificationType>().Where(t => t != NotificationType.GateReminder && !IsPersonal(t))];

    /// <summary>The idempotency key of a logical notification: <c>&lt;type&gt;:&lt;source id&gt;</c>.</summary>
    public static string Key(NotificationType type, Guid sourceId) => $"{type.ToWire()}:{sourceId:D}";

    public static bool TryParseKey(string? key, out NotificationType type, out Guid sourceId)
    {
        type = default;
        sourceId = Guid.Empty;
        var separator = key?.IndexOf(':', StringComparison.Ordinal) ?? -1;
        return separator > 0
            && EnumStrings.TryParse(key![..separator], out type)
            && Guid.TryParseExact(key[(separator + 1)..], "D", out sourceId);
    }

    /// <summary>Whether the user's preferences (§2) let <paramref name="type"/> into their notification centre.</summary>
    public static bool Wants(NotificationType type, IReadOnlyCollection<NotificationType>? mutedTypes) =>
        mutedTypes is null || !mutedTypes.Contains(type);

    /// <summary>
    /// FR-48: one-click approve/reject links exist only for spec, plan and pre-release gates. An escalation needs a decision
    /// (continue, rollback with a target, accept), so its notification links to the project page.
    /// </summary>
    public static bool OffersApprovalLinks(string type) =>
        type is SdlcGates.SpecApproval or SdlcGates.PlanApproval or SdlcGates.PreRelease;

    /// <summary>
    /// The app page a notification opens (a relative path; never an approval token). <paramref name="artifactType"/> picks
    /// the artifact page of <c>artifact_ready</c>; <paramref name="deploymentTarget"/> picks the page that redeploys a failed
    /// deployment (production: Release; preview: Review), and of a failed host-mode migration, which has no run on the
    /// Migrations page (<paramref name="hasMigrationRun"/>). Personal and project-less notifications open
    /// <c>/connections</c> or the build projects list. FR-528: project pages are under <c>/build</c> (<see cref="BuildProjectPaths"/>).
    /// </summary>
    public static string LinkPath(NotificationType type, Guid? projectId, string? artifactType = null, string? deploymentTarget = null, bool hasMigrationRun = false)
    {
        if (type == NotificationType.ConnectionInvalid)
        {
            return "/connections";
        }

        if (projectId is not { } id)
        {
            return BuildProjectPaths.List;
        }

        return type switch
        {
            NotificationType.ArtifactReady when !string.IsNullOrEmpty(artifactType) => BuildProjectPaths.Project(id, $"artifacts/{Uri.EscapeDataString(artifactType)}"),
            NotificationType.StepBlocked => BuildProjectPaths.Project(id, "execution"),
            NotificationType.RunFailed or NotificationType.BudgetExceeded => BuildProjectPaths.Project(id, "runs"),
            NotificationType.ReviewCompleted or NotificationType.PreviewReady => BuildProjectPaths.Project(id, "review"),
            NotificationType.DeploymentFailed when deploymentTarget == "preview" => BuildProjectPaths.Project(id, "review"),
            NotificationType.MigrationFailed when hasMigrationRun => BuildProjectPaths.Project(id, "migrations"),
            NotificationType.MigrationFailed when deploymentTarget == "preview" => BuildProjectPaths.Project(id, "review"),
            NotificationType.MigrationFailed => BuildProjectPaths.Project(id, "release"),
            NotificationType.DatabaseProvisioningFailed or NotificationType.DatabaseExpiring or NotificationType.DeploymentTargetAttention => BuildProjectPaths.Project(id, "settings/deployment"),
            NotificationType.ReleaseAwaitingMerge or NotificationType.DeploymentFailed => BuildProjectPaths.Project(id, "release"),
            NotificationType.LlmBindingCleared => BuildProjectPaths.Project(id, "settings/llm"),
            NotificationType.GitBindingCleared => BuildProjectPaths.Project(id, "settings/git"),
            NotificationType.StackProfileReady => BuildProjectPaths.Project(id, "analysis"),
            NotificationType.TrackerImportFailed => BuildProjectPaths.Project(id, "refinement"),
            _ => BuildProjectPaths.Project(id),
        };
    }

    /// <summary>
    /// FR-613 (1.1.0): the page a gate notification (<c>gate_required</c>, <c>gate_reminder</c>, <c>gate_overdue</c>)
    /// opens: a Build project's page (as before), an engine project's run page, or the app's run page for an app's
    /// workspace (its runs are shown under the app). Without the run (or the app) it is the engine project's page, or the
    /// gate inbox.
    /// </summary>
    public static string GateLinkPath(ProjectKind kind, Guid projectId, Guid? runId, Guid? appId) => kind switch
    {
        ProjectKind.Engine when runId is { } run => $"/engine/{projectId:D}/runs/{run:D}",
        ProjectKind.Engine => $"/engine/{projectId:D}",
        ProjectKind.App when appId is { } app && runId is { } run => $"/apps/{app:D}/runs/{run:D}",
        ProjectKind.App => "/gates",
        _ => BuildProjectPaths.Project(projectId),
    };

    /// <summary>
    /// Budget notifications are deduplicated per budget state: every refused start writes a <c>BUDGET_EXCEEDED</c> event
    /// (the audit trail), but only the first refusal since the project's token budget was last set notifies. A refusal
    /// notifies when there is no earlier refusal (<paramref name="previousRefusalAt"/> is <c>null</c>) or the budget was
    /// changed (raised, lowered or cleared) at or after the previous refusal. Used tokens are never reset, so the budget
    /// value is the only thing that changes the budget state.
    /// </summary>
    public static bool NotifiesBudgetExceeded(DateTimeOffset? previousRefusalAt, IEnumerable<DateTimeOffset> budgetChangesAt)
    {
        ArgumentNullException.ThrowIfNull(budgetChangesAt);
        return previousRefusalAt is not { } previous || budgetChangesAt.Any(changedAt => changedAt >= previous);
    }

    /// <summary>The notification types, for validating preference updates.</summary>
    public static IReadOnlyList<NotificationType> All { get; } = Enum.GetValues<NotificationType>();
}
