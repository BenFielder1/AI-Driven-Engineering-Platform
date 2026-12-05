namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>FR-276: one problem in a definition: a §4.49 code, the YAML path (e.g. <c>stages[1].validate[0].guard</c>;
/// <c>$</c> for the whole document) and a human-readable message.</summary>
public sealed record DefinitionError(string Code, string Path, string Message)
{
    public override string ToString() => $"{Code} at {Path}: {Message}";
}

/// <summary>FR-276: the validator codes of §4.49 (exact values).</summary>
public static class DefinitionErrorCodes
{
    /// <summary>The YAML doesn't parse, a key has the wrong type, or a value is out of range or not allowed.</summary>
    public const string Parse = "DEF_PARSE";

    public const string DuplicateId = "DEF_DUPLICATE_ID";
    public const string UnknownStage = "DEF_UNKNOWN_STAGE";
    public const string UnknownArtifact = "DEF_UNKNOWN_ARTIFACT";
    public const string UnknownStatus = "DEF_UNKNOWN_STATUS";
    public const string UnknownGuard = "DEF_UNKNOWN_GUARD";
    public const string UnknownHandler = "DEF_UNKNOWN_HANDLER";
    public const string UnknownTool = "DEF_UNKNOWN_TOOL";
    public const string UnknownJobType = "DEF_UNKNOWN_JOB_TYPE";
    public const string StageKind = "DEF_STAGE_KIND";
    public const string UnreachableStage = "DEF_UNREACHABLE_STAGE";
    public const string UncappedLoop = "DEF_UNCAPPED_LOOP";
    public const string LoopForward = "DEF_LOOP_FORWARD";
    public const string SchemaNotFound = "DEF_SCHEMA_NOT_FOUND";
    public const string ArtifactNoProducer = "DEF_ARTIFACT_NO_PRODUCER";
    public const string UnknownSetting = "DEF_UNKNOWN_SETTING";
    public const string TriggerNotSupported = "DEF_TRIGGER_NOT_SUPPORTED";

    /// <summary>FR-295, D-0.7.0-33: an agent stage's prompt isn't one its pack registered.</summary>
    public const string UnknownPrompt = "DEF_UNKNOWN_PROMPT";

    /// <summary>
    /// FR-352 (0.8.0): a project-scope artifact a run would produce (a stage or agent output, a gate's <c>approves</c>, a
    /// pack handler's product) or supply (<c>input: true</c>), or declared differently from another pipeline sharing its
    /// key (D-0.8.0-19).
    /// </summary>
    public const string ScopeInput = "DEF_SCOPE_INPUT";

    /// <summary>FR-343 (0.8.0): a stage in one branch of a <c>parallel</c> group reads an artifact another branch of the
    /// same group produces.</summary>
    public const string BranchInput = "DEF_BRANCH_INPUT";

    /// <summary>FR-344, FR-347 (0.8.0): a <c>routes:</c> entry or <c>on_veto.to</c> that isn't an earlier stage.</summary>
    public const string RouteTarget = "DEF_ROUTE_TARGET";

    /// <summary>FR-358 (0.8.0): a tool an agent stage or binding lists whose registered tier is above its
    /// <c>tool_policy.max_tier</c> (default <c>write</c>).</summary>
    public const string ToolTier = "DEF_TOOL_TIER";

    /// <summary>FR-345 (0.8.0, also FR-344 and FR-349 agent references, and FR-355/FR-356 map, reduce and conversation
    /// agents): an agent key the stage doesn't bind in <c>agents:</c>.</summary>
    public const string FanOutAgent = "DEF_FANOUT_AGENT";

    /// <summary>FR-354 (0.8.0): a <c>followups:</c> entry whose stage isn't a top-level stage, is listed twice, is reached by
    /// the main flow (a start, the linear default, <c>on_success</c>, <c>on_reject</c>, <c>loop</c>, a route or
    /// <c>on_veto</c>), or whose <c>after</c> is empty, repeats a duration or holds one that isn't <c>&lt;n&gt;d|h|m</c> with
    /// <c>n</c> &gt; 0. FR-394 (0.9.0): or whose stage isn't an agent or handler stage with an output.</summary>
    public const string FollowUpStage = "DEF_FOLLOWUP_STAGE";

    /// <summary>FR-394 (0.9.0): a repeating <c>followups:</c> entry on a stage that isn't a handler stage, with both
    /// <c>after</c> and <c>every</c>, with <c>every</c> or <c>for</c> missing, <c>every</c> under 1h, or <c>for</c> not
    /// between <c>every</c> and 400d.</summary>
    public const string FollowUpRepeat = "DEF_FOLLOWUP_REPEAT";

    /// <summary>FR-355 (0.8.0): a <c>map.over</c> that isn't <c>&lt;artifact key&gt;[.&lt;array path&gt;]</c> naming a JSON
    /// artifact the stage can read (one of its inputs, or an output of an earlier stage).</summary>
    public const string MapSource = "DEF_MAP_SOURCE";

    /// <summary>FR-356 (0.8.0): a <c>conversation</c> without 2–6 participants, with a missing or repeated role or agent, or
    /// whose <c>opener</c> isn't one of the roles.</summary>
    public const string ConversationParticipants = "DEF_CONVERSATION_PARTICIPANTS";

    /// <summary>FR-373 (0.9.0): an <c>outcomes:</c> entry whose <c>target.stage</c> isn't an agent stage with an output (no
    /// fan-out, variants, map or conversation), or whose <c>prediction.artifact</c> isn't that stage's (JSON) output or whose
    /// <c>prediction.path</c> isn't a dot-separated path.</summary>
    public const string OutcomeTarget = "DEF_OUTCOME_TARGET";

    /// <summary>FR-373 (0.9.0): a <c>probability_brier</c> outcome without <c>prediction</c>, or a <c>number</c> outcome
    /// with one.</summary>
    public const string OutcomeKind = "DEF_OUTCOME_KIND";

    /// <summary>FR-373 (0.9.0): an outcome metric name that is missing, not a lower-case name or declared twice.</summary>
    public const string OutcomeMetric = "DEF_OUTCOME_METRIC";

    /// <summary>FR-465, §4.105 (1.0.0): a user pack's definition names a guard or a handler (<c>handler:</c>,
    /// <c>handlers:</c>, a <c>guard</c> in <c>requires</c>, <c>validate</c>, <c>veto</c>, <c>stop</c> or
    /// <c>aggregate.disagreement</c>, <c>map.handler</c>, <c>reduce.handler</c>).</summary>
    public const string UserPackCode = "DEF_USER_PACK_CODE";

    /// <summary>FR-465, §4.105: a user pack's definition names a tool, agent prompt or artefact the pack doesn't own, or
    /// its pipeline id isn't the expected one or equals an official pipeline id.</summary>
    public const string UserPackReference = "DEF_USER_PACK_REFERENCE";

    /// <summary>FR-465, §4.105: a field a user pack may not use (<c>job_type</c> other than <c>agent.run</c>,
    /// <c>enqueue_on_enter</c>, <c>settings</c>, <c>concurrency.exclusive</c>, <c>status_changes</c>).</summary>
    public const string UserPackField = "DEF_USER_PACK_FIELD";

    /// <summary>FR-465, §4.105: a user pack's definition is over one of the §4.105 limits.</summary>
    public const string UserPackLimit = "DEF_USER_PACK_LIMIT";

    /// <summary>FR-509, §4.120 (1.0.0): a declared input a place can't supply (<c>output</c> on a <c>requires</c> or a
    /// handler, <c>aggregate</c> outside an aggregating stage, <c>version: pinned</c> on an artifact that isn't
    /// <c>scope: project</c>), or (from M94) a rule of the wrong type for its place.</summary>
    public const string RuleInput = "DEF_RULE_INPUT";

    /// <summary>Every code, in §4.49 table order, then the §4.105 user-pack codes, then <see cref="RuleInput"/>.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Parse, DuplicateId, UnknownStage, UnknownArtifact, UnknownStatus, UnknownGuard, UnknownHandler, UnknownTool,
        UnknownJobType, StageKind, UnreachableStage, UncappedLoop, LoopForward, SchemaNotFound, ArtifactNoProducer,
        UnknownSetting, TriggerNotSupported, UnknownPrompt, ScopeInput, BranchInput, RouteTarget, ToolTier,
        FanOutAgent, FollowUpStage, MapSource, ConversationParticipants, OutcomeTarget, OutcomeKind, OutcomeMetric, FollowUpRepeat,
        UserPackCode, UserPackReference, UserPackField, UserPackLimit, RuleInput,
    ];

    /// <summary>
    /// Parse errors plus validator errors as one list: a validator error at a path the parser already reported (a value
    /// of the wrong type reads as missing) is dropped, so each problem is reported once.
    /// </summary>
    public static IReadOnlyList<DefinitionError> Merge(IReadOnlyList<DefinitionError> parseErrors, IReadOnlyList<DefinitionError> validationErrors)
    {
        ArgumentNullException.ThrowIfNull(parseErrors);
        ArgumentNullException.ThrowIfNull(validationErrors);
        var parsedPaths = parseErrors.Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
        return [.. parseErrors, .. validationErrors.Where(e => !parsedPaths.Contains(e.Path))];
    }
}
