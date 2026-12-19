using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// A logical notification ready to show or send: its text, the app page it opens, and its gate (gate types).
/// <see cref="ProjectId"/> is <c>null</c> (and <see cref="ProjectName"/> empty) for a personal notification raised outside any
/// project; <see cref="RecipientUserId"/> is the one recipient of a personal notification (FR-92).
/// </summary>
public sealed record ComposedNotification(
    NotificationType Type,
    Guid? ProjectId,
    string ProjectName,
    Guid SourceId,
    NotificationText Text,
    string LinkPath,
    ApprovalGate? Gate)
{
    public Guid? RecipientUserId { get; init; }

    /// <summary>§4.142: the user whose action raised the event (its audit actor), who isn't told about it; <c>null</c> for
    /// background work and gate notifications.</summary>
    public Guid? ActorUserId { get; init; }

    /// <summary>FR-155: <c>false</c> when the event is recorded without a notification (<see cref="NotificationRules.Notifies"/>).</summary>
    public bool Notifies { get; init; } = true;

    /// <summary>FR-613 (1.1.0): the owner of the app whose workspace the project is; <c>null</c> for other projects. An app's
    /// gates (and what else needs an Owner) go to the app's owner.</summary>
    public Guid? AppOwnerUserId { get; init; }

    public string Key => NotificationRules.Key(Type, SourceId);
}

/// <summary>
/// FR-47: reads what a notification is about from the database — the gate for gate notifications, the audit event for the
/// others — and words it with <see cref="NotificationMessages"/>. Used when the notification job fans out and again on
/// every channel retry, so retries need nothing stored but the key.
/// </summary>
public sealed class NotificationComposer(TevrinDbContext db)
{
    /// <summary>The notification, or <c>null</c> when its project, gate or event no longer exists.</summary>
    public async Task<ComposedNotification?> ComposeAsync(Guid? projectId, NotificationType type, Guid sourceId, CancellationToken cancellationToken)
    {
        string? projectName;
        var kind = ProjectKind.Sdlc;
        AppRef? app = null;
        if (projectId is { } id)
        {
            var project = await db.Projects.AsNoTracking()
                .Where(p => p.Id == id)
                .Select(p => new { p.Name, p.Kind })
                .FirstOrDefaultAsync(cancellationToken);
            if (project is null)
            {
                return null;
            }

            (projectName, kind) = (project.Name, project.Kind);
            if (kind == ProjectKind.App)
            {
                // FR-613: an app's workspace is the app's: its notifications go to the app's owner and open its run pages.
                app = await db.AppWorkspaces.AsNoTracking()
                    .Where(w => w.ProjectId == id)
                    .Join(db.DeveloperApps, w => w.AppId, a => a.Id, (w, a) => new AppRef(a.Id, a.OwnerUserId))
                    .FirstOrDefaultAsync(cancellationToken);
            }
        }
        else if (NotificationRules.IsPersonal(type))
        {
            projectName = string.Empty;
        }
        else
        {
            return null;
        }

        if (NotificationRules.IsAboutGate(type))
        {
            // FR-613: the gates of every project kind (a Build project's, an engine project's, an app's).
            var gate = await db.ApprovalGates.AsNoTracking().FirstOrDefaultAsync(g => g.Id == sourceId && g.ProjectId == projectId, cancellationToken);
            if (gate is null)
            {
                return null;
            }

            var artifact = gate.ArtifactId is { } artifactId
                ? await db.Artifacts.AsNoTracking().Where(a => a.Id == artifactId).Select(a => new { a.Type, a.Version }).FirstOrDefaultAsync(cancellationToken)
                : null;
            var facts = new NotificationFacts(type, projectName)
            {
                GateType = gate.Type,
                ArtifactType = artifact?.Type,
                ArtifactVersion = artifact?.Version,
            };
            var link = NotificationRules.GateLinkPath(kind, projectId!.Value, gate.PipelineRunId, app?.AppId);
            return new ComposedNotification(type, projectId, projectName, sourceId, NotificationMessages.Compose(facts), link, gate)
            {
                AppOwnerUserId = app?.OwnerUserId,
            };
        }

        var source = await db.Events.AsNoTracking()
            .Where(e => e.Id == sourceId && e.ProjectId == projectId)
            .Select(e => new { e.Type, e.Payload, e.Actor })
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            return null;
        }

        var payload = source.Payload;
        var read = ReadFacts(type, projectName, payload);
        read = read with { Reason = SourceReason(type, source.Type) ?? read.Reason };
        return new ComposedNotification(
            type,
            projectId,
            projectName,
            sourceId,
            NotificationMessages.Compose(read),
            NotificationRules.LinkPath(type, projectId, read.ArtifactType, read.DeploymentEnvironment, HasRunId(payload)),
            null)
        {
            RecipientUserId = NotificationRules.RecipientField(type) is { } field ? UserId(payload, field) : null,
            ActorUserId = Guid.TryParse(source.Actor, out var actorId) ? actorId : null,
            Notifies = NotificationRules.Notifies(read),
            AppOwnerUserId = app?.OwnerUserId,
        };
    }

    private sealed record AppRef(Guid AppId, Guid OwnerUserId);

    /// <summary>
    /// The reason the source event itself gives a type raised by more than one event: an expiry warning
    /// (<c>CONNECTION_EXPIRING</c>) rather than a rejected connection, and a failed Stack Analyst run rather than a draft (FR-165, FR-193).
    /// </summary>
    private static string? SourceReason(NotificationType type, string eventType) => (type, eventType) switch
    {
        (NotificationType.ConnectionInvalid, EventTypes.ConnectionExpiring) => NotificationRules.ConnectionExpiringReason,
        (NotificationType.StackProfileReady, EventTypes.RunFailed) => NotificationRules.StackProfileRunFailedReason,
        _ => null,
    };

    /// <summary>
    /// The user an event payload names in <paramref name="field"/>: the connection's owner (<c>userId</c>) of
    /// <c>CONNECTION_INVALID</c> and <c>CONNECTION_EXPIRING</c>, the importer (<c>importedBy</c>) of <c>TRACKER_IMPORT_FAILED</c>.
    /// </summary>
    private static Guid? UserId(string payload, string field)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(field, out var value)
                && value.ValueKind == JsonValueKind.String
                && value.TryGetGuid(out var userId)
                    ? userId
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether a <c>MIGRATION_RUN_FAILED</c> payload names a recorded run (host-mode migrations have none).</summary>
    private static bool HasRunId(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("runId", out var value)
                && value.ValueKind == JsonValueKind.String;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static NotificationFacts ReadFacts(NotificationType type, string projectName, string payload)
    {
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(payload);
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return new NotificationFacts(type, projectName);
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return new NotificationFacts(type, projectName);
        }

        return new NotificationFacts(type, projectName)
        {
            ArtifactType = type == NotificationType.ArtifactReady ? Text(root, "type") : null,
            ArtifactVersion = Int(root, "version"),
            StepNumber = Int(root, "stepNumber"),
            Attempts = Int(root, "attempt"),
            Agent = Text(root, "agent"),
            ErrorCode = Text(root, "errorCode"),
            Cycle = Int(root, "cycle"),
            Score = root.TryGetProperty("overallScore", out var score) && score.ValueKind == JsonValueKind.Number
                ? score.GetDecimal().ToString("0.###", CultureInfo.InvariantCulture)
                : null,
            Decision = Text(root, "decision"),
            Tag = Text(root, "tag"),
            FromVersion = Int(root, "fromCheckpoint") ?? Int(root, "fromVersion"),
            TargetVersion = Int(root, "targetCheckpoint") ?? Int(root, "targetVersion"),
            Reason = type is NotificationType.Rollback or NotificationType.LlmBindingCleared or NotificationType.GitBindingCleared
                or NotificationType.DatabaseExpiring or NotificationType.DeploymentTargetAttention
                ? Text(root, "reason")
                : null,
            PullRequestUrl = Text(root, "pullRequestUrl"),
            Provider = Text(root, "provider"),
            DeploymentEnvironment = Text(root, "target") ?? Text(root, "environment"),
            Component = Text(root, "component"),
            ExpiresAt = root.TryGetProperty("expiresAt", out var expiresAt) && expiresAt.ValueKind == JsonValueKind.String && expiresAt.TryGetDateTimeOffset(out var expiry)
                ? expiry
                : null,
            DeploymentUrl = Text(root, "url"),
            ReleaseVersion = Text(root, "releaseVersion"),
            MergeReasons = root.TryGetProperty("reasons", out var reasons) && reasons.ValueKind == JsonValueKind.Array
                ? [.. reasons.EnumerateArray().Select(r => r.ValueKind == JsonValueKind.Object ? Text(r, "message") : null).OfType<string>()]
                : [],
        };
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Int(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}
