namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-518 (1.0.0, §4.121) and FR-621 (1.1.0, §4.130): the studio rules, embedded as <c>rules/&lt;key&gt;.rule.yaml</c>, and
/// FR-519's and FR-627's aliases from each 0.9.0 or 1.0.0 guard or handler name they replaced. A run pinned to an earlier
/// <c>content-studio</c> definition runs these rules where it names the old names.
/// </summary>
public static class StudioRules
{
    /// <summary>§5.2: the brief's 200,000-character total, a requires-rule on <c>scout</c> (was
    /// <see cref="StudioGuardNames.BriefLimits"/>).</summary>
    public const string BriefLimits = "brief-limits";

    /// <summary>FR-401, §4.89 V1: the repeat veto on <c>scout</c> (was <see cref="StudioGuardNames.RepeatTopic"/>).</summary>
    public const string RepeatTopic = "repeat-topic";

    /// <summary>FR-401, §4.89 R1–R4: validates <c>research_notes</c> (was <see cref="StudioGuardNames.ResearchGrounding"/>).</summary>
    public const string ResearchGrounding = "research-grounding";

    /// <summary>FR-402, §4.90 S1–S6: validates <c>script</c> (was <see cref="StudioGuardNames.ScriptTraceability"/>).</summary>
    public const string ScriptTraceability = "script-traceability";

    /// <summary>FR-404, §4.91 P1–P3: validates each <c>package</c> variant (was <see cref="StudioGuardNames.PackageRules"/>).</summary>
    public const string PackageRules = "package-rules";

    /// <summary>FR-405, §4.92: the production pack template (was <see cref="StudioHandlerNames.Render"/>).</summary>
    public const string Render = "render";

    /// <summary>The rule keys, in registration order.</summary>
    public static IReadOnlyList<string> All { get; } = [BriefLimits, RepeatTopic, ResearchGrounding, ScriptTraceability, PackageRules, Render];

    /// <summary>FR-519, FR-627: each converted earlier name and the rule that replaced it.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [StudioGuardNames.BriefLimits] = BriefLimits,
        [StudioGuardNames.RepeatTopic] = RepeatTopic,
        [StudioGuardNames.ResearchGrounding] = ResearchGrounding,
        [StudioGuardNames.ScriptTraceability] = ScriptTraceability,
        [StudioGuardNames.PackageRules] = PackageRules,
        [StudioHandlerNames.Render] = Render,
    };
}
