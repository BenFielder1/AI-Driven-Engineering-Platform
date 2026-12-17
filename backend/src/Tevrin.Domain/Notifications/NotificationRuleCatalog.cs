namespace Tevrin.Domain.Notifications;

/// <summary>
/// FR-591 (1.1.0), §4.142: an event a user sets notification rules for. Wire values are snake_case. Every
/// <see cref="NotificationType"/> is a rule event with the same wire value (<see cref="NotificationRuleCatalog.ForType"/>),
/// so the mutes of 1.0.0 convert one to one; the others name events of §4.142 that later work raises (input needed, tool
/// approval, a finished or paused run, a retiring model, a new contract version, a report's outcome, and the Security group).
/// </summary>
public enum NotificationRuleEvent
{
    // Waiting for you
    GateRequired,
    GateReminder,
    GateOverdue,
    ArtifactReady,
    StackProfileReady,
    ReleaseAwaitingMerge,
    InputRequired,
    BudgetExceeded,
    ToolApproval,

    // Runs
    RunFailed,
    TrackerImportFailed,
    StepBlocked,
    RunFinished,
    RunPausedReminder,
    ReviewCompleted,

    // Releases and deployments
    ReleaseCompleted,
    ReleaseFailed,
    Rollback,
    DeploymentFailed,
    PreviewReady,
    DatabaseProvisioningFailed,
    DatabaseExpiring,
    MigrationFailed,
    DeploymentTargetAttention,

    // Connections and account
    ConnectionInvalid,
    LlmBindingCleared,
    GitBindingCleared,
    ModelRetiring,
    ContractVersionPublished,
    ReportOutcome,

    // Security
    PasswordChanged,
    AppConnected,
    RegistrationChanged,
}

/// <summary>§4.142: the groups of the Settings → Notifications table, in display order.</summary>
public enum NotificationRuleGroup
{
    WaitingForYou,
    Runs,
    ReleasesAndDeployments,
    ConnectionsAndAccount,
    Security,
}

/// <summary>§4.142, §5 <c>user_notification_rules.email</c>: no email, one at once, or a line in the daily digest.</summary>
public enum EmailDelivery
{
    Off,
    Now,
    Digest,
}

/// <summary>A user's choice for one event: in-app notice on or off, and how email is sent.</summary>
public sealed record RuleChoice(bool InApp, EmailDelivery Email);

/// <summary>
/// One row of §4.142's table: the event, its group, its default and whether a user can change it. <see cref="Actionable"/>
/// events ask for a decision (approve or reject, answer, merge): they reach only users who can act on them
/// (<see cref="RequiredRole"/>, as the gate rules allow), on every channel; the other events reach a personal channel from
/// every project its owner belongs to, whatever their role.
/// </summary>
public sealed record NotificationRuleDefinition(NotificationRuleEvent Event, NotificationRuleGroup Group, RuleChoice Default, bool Locked)
{
    public bool Actionable { get; init; }

    /// <summary>The project role that may act on an <see cref="Actionable"/> event; <see langword="null"/> otherwise.</summary>
    public Access.ProjectRole? RequiredRole => Actionable ? Access.ProjectRole.Owner : null;
}

/// <summary>
/// FR-591, §4.142: the events, their groups and their defaults. In app is on for every event. Email: "Waiting for you"
/// and "Connections and account" at once; "Runs" and "Releases and deployments" send failures at once and the rest in the
/// digest (a blocked step, a rollback, a database or migration problem and a target that needs attention count as
/// failures). "Security" is always on in app and by email and can't be changed. Personal channels receive nothing unless
/// the user picks the event for the channel.
/// </summary>
public static class NotificationRuleCatalog
{
    private static readonly RuleChoice AtOnce = new(true, EmailDelivery.Now);
    private static readonly RuleChoice InDigest = new(true, EmailDelivery.Digest);

    /// <summary>Every event in display order (group, then the order of §4.142).</summary>
    public static IReadOnlyList<NotificationRuleDefinition> All { get; } =
    [
        Row(NotificationRuleEvent.GateRequired, NotificationRuleGroup.WaitingForYou, AtOnce) with { Actionable = true },
        Row(NotificationRuleEvent.GateReminder, NotificationRuleGroup.WaitingForYou, AtOnce) with { Actionable = true },
        Row(NotificationRuleEvent.GateOverdue, NotificationRuleGroup.WaitingForYou, AtOnce) with { Actionable = true },
        Row(NotificationRuleEvent.ArtifactReady, NotificationRuleGroup.WaitingForYou, AtOnce),
        Row(NotificationRuleEvent.StackProfileReady, NotificationRuleGroup.WaitingForYou, AtOnce),
        Row(NotificationRuleEvent.ReleaseAwaitingMerge, NotificationRuleGroup.WaitingForYou, AtOnce) with { Actionable = true },
        Row(NotificationRuleEvent.InputRequired, NotificationRuleGroup.WaitingForYou, AtOnce) with { Actionable = true },
        Row(NotificationRuleEvent.BudgetExceeded, NotificationRuleGroup.WaitingForYou, AtOnce),
        Row(NotificationRuleEvent.ToolApproval, NotificationRuleGroup.WaitingForYou, AtOnce) with { Actionable = true },

        Row(NotificationRuleEvent.RunFailed, NotificationRuleGroup.Runs, AtOnce),
        Row(NotificationRuleEvent.TrackerImportFailed, NotificationRuleGroup.Runs, AtOnce),
        Row(NotificationRuleEvent.StepBlocked, NotificationRuleGroup.Runs, AtOnce),
        Row(NotificationRuleEvent.RunFinished, NotificationRuleGroup.Runs, InDigest),
        Row(NotificationRuleEvent.RunPausedReminder, NotificationRuleGroup.Runs, InDigest),
        Row(NotificationRuleEvent.ReviewCompleted, NotificationRuleGroup.Runs, InDigest),

        Row(NotificationRuleEvent.ReleaseCompleted, NotificationRuleGroup.ReleasesAndDeployments, InDigest),
        Row(NotificationRuleEvent.ReleaseFailed, NotificationRuleGroup.ReleasesAndDeployments, AtOnce),
        Row(NotificationRuleEvent.Rollback, NotificationRuleGroup.ReleasesAndDeployments, AtOnce),
        Row(NotificationRuleEvent.DeploymentFailed, NotificationRuleGroup.ReleasesAndDeployments, AtOnce),
        Row(NotificationRuleEvent.PreviewReady, NotificationRuleGroup.ReleasesAndDeployments, InDigest),
        Row(NotificationRuleEvent.DatabaseProvisioningFailed, NotificationRuleGroup.ReleasesAndDeployments, AtOnce),
        Row(NotificationRuleEvent.DatabaseExpiring, NotificationRuleGroup.ReleasesAndDeployments, AtOnce),
        Row(NotificationRuleEvent.MigrationFailed, NotificationRuleGroup.ReleasesAndDeployments, AtOnce),
        Row(NotificationRuleEvent.DeploymentTargetAttention, NotificationRuleGroup.ReleasesAndDeployments, AtOnce),

        Row(NotificationRuleEvent.ConnectionInvalid, NotificationRuleGroup.ConnectionsAndAccount, AtOnce),
        Row(NotificationRuleEvent.LlmBindingCleared, NotificationRuleGroup.ConnectionsAndAccount, AtOnce),
        Row(NotificationRuleEvent.GitBindingCleared, NotificationRuleGroup.ConnectionsAndAccount, AtOnce),
        Row(NotificationRuleEvent.ModelRetiring, NotificationRuleGroup.ConnectionsAndAccount, AtOnce),
        Row(NotificationRuleEvent.ContractVersionPublished, NotificationRuleGroup.ConnectionsAndAccount, AtOnce),
        Row(NotificationRuleEvent.ReportOutcome, NotificationRuleGroup.ConnectionsAndAccount, AtOnce),

        new(NotificationRuleEvent.PasswordChanged, NotificationRuleGroup.Security, AtOnce, Locked: true),
        new(NotificationRuleEvent.AppConnected, NotificationRuleGroup.Security, AtOnce, Locked: true),
        new(NotificationRuleEvent.RegistrationChanged, NotificationRuleGroup.Security, AtOnce, Locked: true),
    ];

    private static readonly Dictionary<NotificationRuleEvent, NotificationRuleDefinition> ByEvent = All.ToDictionary(d => d.Event);

    /// <summary>The definition of <paramref name="ruleEvent"/>.</summary>
    public static NotificationRuleDefinition For(NotificationRuleEvent ruleEvent) =>
        ByEvent.TryGetValue(ruleEvent, out var definition)
            ? definition
            : throw new ArgumentOutOfRangeException(nameof(ruleEvent), ruleEvent, "Unknown notification rule event.");

    /// <summary>The rule event of a notification type: the event with the same name (and wire value).</summary>
    public static NotificationRuleEvent ForType(NotificationType type) =>
        Enum.Parse<NotificationRuleEvent>(type.ToString());

    /// <summary>The notification type a rule event is raised as today, or <see langword="null"/> when nothing raises it yet.</summary>
    public static NotificationType? TypeOf(NotificationRuleEvent ruleEvent) =>
        Enum.TryParse<NotificationType>(ruleEvent.ToString(), out var type) && Enum.IsDefined(type) ? type : null;

    /// <summary>Whether a notification of <paramref name="type"/> asks for a decision only some members may make.</summary>
    public static bool IsActionable(NotificationType type) => For(ForType(type)).Actionable;

    private static NotificationRuleDefinition Row(NotificationRuleEvent ruleEvent, NotificationRuleGroup group, RuleChoice choice) =>
        new(ruleEvent, group, choice, Locked: false);
}
