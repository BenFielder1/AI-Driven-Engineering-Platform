using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Notifications;

namespace Tevrin.Engine.Runtime.Runs;

/// <summary>FR-613 (1.1.0): the gates the driver raises are announced through the host's gate hook, in the gate's save.</summary>
public sealed partial class EngineRunDriver
{
    private static readonly IGateNotifications NoGateNotifications = new NoGateNotifications();

    /// <summary>The host's gate notifications (none when it registers no hook).</summary>
    private IGateNotifications GateNotifications =>
        services.GetService(typeof(IGateNotifications)) as IGateNotifications ?? NoGateNotifications;

    /// <summary>FR-347, FR-344, FR-348: a backward move (in the caller's save); an escalation it raises is announced.</summary>
    private Task BackAsync(PipelineRun run, PipelineDefinition definition, BackwardMove move, CancellationToken cancellationToken) =>
        EngineRunMoves.BackAsync(db, jobs, run, definition, move, PipelineTransitionKinds.Route, time.GetUtcNow(), cancellationToken, GateNotifications);
}
