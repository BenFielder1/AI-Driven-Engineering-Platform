using Tevrin.Domain.Notifications;
using Tevrin.Engine.Domain.Notifications;
using Tevrin.Engine.Runtime.Notifications;

namespace Tevrin.Api.Features.Notifications;

/// <summary>
/// FR-48, FR-613 (1.1.0): one-click approval links for the SDLC's spec, plan and pre-release gates
/// (<see cref="NotificationRules.OffersApprovalLinks"/>) and for every other pack's stage entry gates
/// (<see cref="ApprovalLinkRules.OffersLinks"/>), in Build, engine and app projects alike.
/// </summary>
public sealed class GateApprovalLinkPolicy : IApprovalLinkPolicy
{
    public bool OffersApprovalLinks(string gateType) =>
        NotificationRules.OffersApprovalLinks(gateType) || ApprovalLinkRules.OffersLinks(gateType);
}
