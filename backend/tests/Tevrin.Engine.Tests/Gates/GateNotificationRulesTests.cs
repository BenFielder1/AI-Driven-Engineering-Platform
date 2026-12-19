using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Notifications;

namespace Tevrin.Engine.Tests.Gates;

/// <summary>FR-613 (1.1.0): which gates offer one-time approval links, and when a gate shows as overdue.</summary>
public sealed class GateNotificationRulesTests
{
    private static readonly DateTimeOffset Created = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("plan_approval", true)]
    [InlineData("approve_cover_letter", true)]
    [InlineData("publish", true)]
    [InlineData(EngineGates.Escalation, false)]
    [InlineData(EngineGates.ToolApproval, false)]
    [InlineData(EngineGates.ExternalAction, false)]
    [InlineData(EngineGates.VariantSelect, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void FR613_a_pack_s_own_approval_gate_offers_links_and_engine_raised_and_choice_gates_do_not(string? type, bool expected) =>
        Assert.Equal(expected, ApprovalLinkRules.OffersLinks(type));

    [Theory]
    [InlineData(GateStatus.Pending, 71.9, false, false)]
    [InlineData(GateStatus.Pending, 72, false, true)]
    [InlineData(GateStatus.Pending, 1, true, true)]
    [InlineData(GateStatus.Approved, 100, true, false)]
    [InlineData(GateStatus.Rejected, 100, false, false)]
    [InlineData(GateStatus.Cancelled, 100, true, false)]
    public void FR611_FR15_a_pending_gate_is_overdue_once_flagged_or_72_hours_old_and_a_decided_gate_never_is(
        GateStatus status, double hours, bool flagged, bool expected) =>
        Assert.Equal(expected, GateTimers.IsOverdue(status, Created, flagged, Created.AddHours(hours)));
}
