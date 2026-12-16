namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-518 (1.0.0, §4.121): the studio rules, embedded as <c>Rules/&lt;key&gt;.rule.yaml</c>, and FR-519's aliases from each
/// 0.9.0 guard name they replaced. A run pinned to the 0.9.0 <c>content-studio</c> definition runs these rules where it names
/// the old names. Stay compiled: <c>studio.repeat-topic</c> (its V1 finding names the earlier run's id, which a
/// <c>from_runs</c> item doesn't carry, and its window counts back from this run's start and leaves out vetoed runs, which
/// <c>from_runs</c> doesn't); <c>studio.research-grounding</c> (R1–R4 come fact by fact and R3 quotes numbers as written,
/// which needs <c>numbers_grounded</c>, a check of its own, so the order can't be kept); <c>studio.script-traceability</c>
/// (S1–S6 come line by line, so one formula builds them, and a long script within the schema's range runs out of the
/// 100,000-step budget); and <c>studio.render</c> (§4.121).
/// </summary>
public static class StudioRules
{
    /// <summary>§5.2: the brief's 200,000-character total, a requires-rule on <c>scout</c> (was
    /// <see cref="StudioGuardNames.BriefLimits"/>).</summary>
    public const string BriefLimits = "brief-limits";

    /// <summary>The rule keys, in registration order.</summary>
    public static IReadOnlyList<string> All { get; } = [BriefLimits];

    /// <summary>FR-519: each converted 0.9.0 name and the rule that replaced it.</summary>
    public static IReadOnlyDictionary<string, string> Aliases { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [StudioGuardNames.BriefLimits] = BriefLimits,
    };
}
