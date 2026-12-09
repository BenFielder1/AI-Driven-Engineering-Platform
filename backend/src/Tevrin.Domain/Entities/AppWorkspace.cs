namespace Tevrin.Domain.Entities;

/// <summary>
/// FR-492, §4.112, §5 <c>app_workspaces</c> (1.0.0, M103): the hidden project (kind <c>app</c>) that holds one app's runs of
/// one pack for one subject, unique per (app, pack, subject). Created on the first run for that triple, with the app's
/// owner as the project's Owner. Deleting the project (the workspace's delete, or the app's) takes this row with it.
/// </summary>
public sealed class AppWorkspace
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AppId { get; set; }

    public Guid PackId { get; set; }

    /// <summary>The app's opaque label (<c>^[A-Za-z0-9._:@-]{1,128}$</c>, <c>default</c> when omitted); never an identity.</summary>
    public string Subject { get; set; } = string.Empty;

    public Guid ProjectId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// FR-492, §4.113, §5 <c>idempotency_keys</c> (1.0.0, M103): an app's <c>Idempotency-Key</c> on a run start, unique per
/// (app, key): the SHA-256 of the request's raw body and the run it started. For 24 hours the same key and body replay
/// that run; a different body is <c>IDEMPOTENCY_CONFLICT</c>. Older rows are deleted by the daily sweep, and go with the
/// run or the app.
/// </summary>
public sealed class IdempotencyKey
{
    public Guid AppId { get; set; }

    public string Key { get; set; } = string.Empty;

    /// <summary>Lowercase hex SHA-256 of the request body's bytes.</summary>
    public string RequestHash { get; set; } = string.Empty;

    public Guid RunId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
