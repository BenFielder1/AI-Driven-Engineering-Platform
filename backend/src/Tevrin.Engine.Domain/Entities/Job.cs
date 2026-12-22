using Tevrin.Engine.Domain.Jobs;

namespace Tevrin.Engine.Domain.Entities;

/// <summary>Outbox + work-queue row (§4.9, D1). Retry and lease policy live in <c>JobPolicy</c>; <see cref="Type"/> is an
/// <see cref="EngineJobTypes"/> value or a type a pack registers (FR-272).</summary>
public sealed class Job
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Type { get; set; } = string.Empty;

    /// <summary>Job payload as raw JSON (schemaless).</summary>
    public string Payload { get; set; } = "{}";

    public Guid? ProjectId { get; set; }

    /// <summary>FR-636 (M133): the step of the project the job runs; null for a job that names none. A plain id without a foreign
    /// key, since steps belong to the host: a job may outlive its step, and its handler checks.</summary>
    public Guid? StepId { get; set; }

    public JobStatus Status { get; set; } = JobStatus.Queued;

    public int Attempts { get; set; }

    public DateTimeOffset RunAfter { get; set; }

    public string? LockedBy { get; set; }

    /// <summary>When the current worker claimed the job; the 5-minute lease (NFR-REL) runs from here.</summary>
    public DateTimeOffset? LockedAt { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}
