using Tevrin.Engine.Domain.Entities;

namespace Tevrin.Engine.Api.Hosting;

/// <summary>
/// FR-611 (1.1.0): what the host knows about a gate that the engine doesn't: the decider's name, and for a pack's own
/// gates the reason line, an escalation's cause and the step it was raised for (the SDLC's escalations). Every field is
/// <c>null</c> when the host has nothing to add.
/// </summary>
public sealed record PipelineGateHostDetails(
    string? DecidedByName,
    string? Reason,
    string? EscalationReason,
    Guid? ExecutionStepId,
    int? StepNumber)
{
    public static PipelineGateHostDetails None { get; } = new(null, null, null, null, null);
}

/// <summary>FR-611: the host's details of gates, read for a page of gates at once (a fixed number of queries).</summary>
public interface IGateDetailsSource
{
    Task<IReadOnlyDictionary<Guid, PipelineGateHostDetails>> DetailsAsync(IReadOnlyList<ApprovalGate> gates, CancellationToken cancellationToken);
}

/// <summary>
/// FR-612 (1.1.0): what the host knows about an agent run that the engine doesn't: the checkpoint it ran at, the name of
/// the LLM connection that paid for it (never the key), and the 0.2.0 agent key its step was planned with. Every field is
/// <c>null</c> when the host has nothing to add.
/// </summary>
public sealed record AgentRunHostDetails(int? Checkpoint, string? CredentialLabel, string? LegacyAgentKey)
{
    public static AgentRunHostDetails None { get; } = new(null, null, null);
}

/// <summary>FR-612: the host's details of agent runs, read for a page of runs at once (a fixed number of queries).</summary>
public interface IAgentRunDetailsSource
{
    Task<IReadOnlyDictionary<Guid, AgentRunHostDetails>> DetailsAsync(IReadOnlyList<AgentRun> runs, CancellationToken cancellationToken);
}
