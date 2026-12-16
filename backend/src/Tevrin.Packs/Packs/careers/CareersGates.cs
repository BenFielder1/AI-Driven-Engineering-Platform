using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Packs.Careers;

/// <summary>FR-380, FR-388: the careers gate keys: the application review, and the engine's escalation (after the
/// traceability rules or the fact-checker still reject the last attempt).</summary>
public static class CareersGates
{
    public const string ApplicationApproval = "application_approval";

    public static IReadOnlyList<string> All { get; } = [ApplicationApproval, EngineGates.Escalation];
}
