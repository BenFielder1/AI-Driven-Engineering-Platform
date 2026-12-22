using Tevrin.Domain.Execution;

namespace Tevrin.Api.Features.Execution;

/// <summary>
/// FR-638: why a step hasn't started, and the numbers of the steps it waits for. <c>reason</c> follows "Step 4 waits:", e.g.
/// "shares App.tsx with step 3".
/// </summary>
public sealed record StepWaitDto(StepWaitKind Kind, IReadOnlyList<int> Steps, string Reason)
{
    internal static StepWaitDto? Of(StepWait? wait) => wait is null ? null : new(wait.Kind, wait.Steps, wait.Reason);
}
