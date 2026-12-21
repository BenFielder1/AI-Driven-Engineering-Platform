namespace Tevrin.Packs.Coach;

/// <summary>FR-339: the prompt template names the definition's agent stages use (one per agent; embedded as
/// <c>agents/&lt;key&gt;.md</c>, FR-623).</summary>
public static class CoachPrompts
{
    public const string PerformanceAnalyst = "coach.performance-analyst";

    public const string ProgrammePlanner = "coach.programme-planner";

    public const string CoachVoice = "coach.coach-voice";

    public static IReadOnlyList<string> All { get; } = [PerformanceAnalyst, ProgrammePlanner, CoachVoice];
}
