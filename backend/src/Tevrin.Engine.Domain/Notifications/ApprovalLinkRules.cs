using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Engine.Domain.Notifications;

/// <summary>
/// FR-48, FR-613 (1.1.0): which gates get one-click approve and reject links. A link carries a plain approve or reject, so
/// a gate gets them when that is all its decision needs: a stage's entry gate (the SDLC's spec, plan and pre-release gates
/// are entry gates too). The gates the engine raises itself (an escalation needs a decision; a tool call or an external
/// action is decided on what it would do, shown on the run page) and a <c>variant_select</c> (it needs a choice) get none,
/// so their notifications link to the page where they are decided. Pure.
/// </summary>
public static class ApprovalLinkRules
{
    public static bool OffersLinks(string? gateType) =>
        !string.IsNullOrWhiteSpace(gateType) && !EngineGates.IsEngineRaised(gateType) && gateType != EngineGates.VariantSelect;
}
