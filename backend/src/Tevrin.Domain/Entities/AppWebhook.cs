namespace Tevrin.Domain.Entities;

/// <summary>FR-498, §4.114 (1.0.0, M104): where one delivery of an app webhook stands.</summary>
public enum AppWebhookDeliveryStatus
{
    /// <summary>Not sent yet, or waiting for its next attempt (<see cref="AppWebhookDelivery.NextAttemptAt"/>).</summary>
    Pending = 0,

    /// <summary>A 2xx answered within 10 seconds.</summary>
    Delivered = 1,

    /// <summary>Every attempt failed (the first and 5 retries), or it could no longer be sent.</summary>
    Failed = 2,
}

/// <summary>
/// FR-498, §4.114, §5 <c>app_webhooks</c> (1.0.0, M104): one of an app's HTTPS webhook URLs (at most 5 per app), with its
/// signing secret (encrypted, returned only when created or rotated), the previous secret during its 24-hour overlap, the
/// events it receives and its delivery health. 20 consecutive failed deliveries pause it. Deleting the app deletes it.
/// </summary>
public sealed class AppWebhook
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AppId { get; set; }

    /// <summary>An <c>https://</c> URL on port 443 with a public host (§4.107's address rules).</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>The current signing secret (<c>whsec_…</c>), Data Protection ciphertext.</summary>
    public string SecretEncrypted { get; set; } = string.Empty;

    /// <summary>The secret before the last rotation, still signed with until <see cref="PreviousSecretExpiresAt"/>.</summary>
    public string? PreviousSecretEncrypted { get; set; }

    public DateTimeOffset? PreviousSecretExpiresAt { get; set; }

    /// <summary>The §4.114 event types it receives (at least one), in the order §4.114 lists them.</summary>
    public IReadOnlyList<string> Events { get; set; } = [];

    /// <summary>A paused webhook gets no new deliveries; the owner resumes it.</summary>
    public bool Paused { get; set; }

    /// <summary>Deliveries that failed in a row since the last one delivered (or since it was resumed).</summary>
    public int FailureStreak { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// FR-498, §4.114, §5 <c>app_webhook_deliveries</c> (1.0.0, M104): one event sent to one webhook, with its own attempts and
/// back-off. The body is rebuilt for each attempt from these ids (it carries no artefact content); the signature is fresh
/// each time. <see cref="RunStatus"/> and <see cref="Stage"/> keep the run's state when the event happened. Kept 30 days.
/// </summary>
public sealed class AppWebhookDelivery
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid WebhookId { get; set; }

    /// <summary>A §4.114 event type, or <c>ping</c> for an owner's test delivery.</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>The run the event is about; <c>null</c> for a test delivery. Not a foreign key: the delivery outlives a
    /// deleted workspace's runs for its 30 days.</summary>
    public Guid? RunId { get; set; }

    /// <summary>The gate of a <c>gate.pending</c> or <c>gate.decided</c> event.</summary>
    public Guid? GateId { get; set; }

    /// <summary>The run's generic status (wire value) when the event happened.</summary>
    public string? RunStatus { get; set; }

    /// <summary>For a gate event, the stage the run was at.</summary>
    public string? Stage { get; set; }

    public AppWebhookDeliveryStatus Status { get; set; }

    /// <summary>Attempts made (each claim counts one).</summary>
    public int Attempts { get; set; }

    /// <summary>When the next attempt is due; <c>null</c> once delivered or failed.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>The HTTP status of the last attempt that got an answer.</summary>
    public int? LastStatusCode { get; set; }

    /// <summary>Why the last attempt failed, short and safe to show (never a secret or the response body).</summary>
    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DeliveredAt { get; set; }
}
