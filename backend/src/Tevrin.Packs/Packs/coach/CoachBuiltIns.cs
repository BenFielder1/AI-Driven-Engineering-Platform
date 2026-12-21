namespace Tevrin.Packs.Coach;

/// <summary>FR-622 (1.1.0): the coach pack's built-in (SPEC §4.130, a Try item kept in C#: rules R1–R5 bucket the logged
/// sessions into 7-day weeks ending on the newest log and compare each plan week with the latest earlier week with volume,
/// which no rule function expresses).</summary>
public static class CoachBuiltIns
{
    public static IReadOnlyList<PackBuiltIn> All { get; } =
    [
        new(CoachPack.PackId, CoachGuardNames.VelocityLoadRules, PackBuiltInKind.Guard, "Velocity and load rules",
            "Checks the draft plan against the Velocity load rules (R1–R5), using the athlete's profile and the last 4 weeks of logged "
            + "sessions: sessions without volume, weekly volume rises past the limit, hard sessions too close together, the taper and "
            + "rest days.",
            ["plan_draft", "athlete_profile", "session_log"], []),
    ];
}
