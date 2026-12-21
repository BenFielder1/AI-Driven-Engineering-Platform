namespace Tevrin.Engine.Domain.Common;

/// <summary>
/// The <c>errorCode</c> values the engine's own rules return (SPEC.md §6). The host's error table (<c>ErrorCodes</c> in
/// Tevrin.Domain) uses the same values and maps every code to its HTTP status.
/// </summary>
public static class EngineErrorCodes
{
    public const string Validation = "VALIDATION";
    public const string Conflict = "CONFLICT";
    public const string BudgetExceeded = "BUDGET_EXCEEDED";
    public const string ArtifactNotDraft = "ARTIFACT_NOT_DRAFT";
    public const string ArtifactLocked = "ARTIFACT_LOCKED";
    public const string MissingInput = "MISSING_INPUT";
    public const string ProviderNotConfigured = "PROVIDER_NOT_CONFIGURED";

    /// <summary>FR-610 (1.1.0): a chosen model is retired or the key can't use it.</summary>
    public const string ModelUnavailable = "MODEL_UNAVAILABLE";
    public const string ProviderError = "PROVIDER_ERROR";

    // FR-287, FR-288: the pipeline state machine's codes (the values of 0.6.1's lifecycle codes).
    public const string PhasePreconditionFailed = "PHASE_PRECONDITION_FAILED";
    public const string GatePending = "GATE_PENDING";
    public const string WrongPhase = "WRONG_PHASE";
    public const string InvalidTargetVersion = "INVALID_TARGET_VERSION";

    /// <summary>A tool result (not an API error): the run used its tool calls or bytes and must answer with what it has.</summary>
    public const string ToolLimit = "TOOL_LIMIT";

    // FR-299–FR-303: the generic API's codes (the host's values).
    public const string NotFound = "NOT_FOUND";
    public const string Forbidden = "FORBIDDEN";
    public const string Unauthenticated = "UNAUTHENTICATED";
    public const string DefinitionUnavailable = "DEFINITION_UNAVAILABLE";

    // FR-330–FR-335 (0.8.0): run control (the host's values).
    public const string RunControlledByHost = "RUN_CONTROLLED_BY_HOST";
    public const string RunAlreadyActive = "RUN_ALREADY_ACTIVE";
    public const string RunNotActive = "RUN_NOT_ACTIVE";
    public const string InputInvalid = "INPUT_INVALID";
    public const string GateNotPending = "GATE_NOT_PENDING";

    // FR-352 (0.8.0): a project-scope artifact the run needs has no locked version.
    public const string SourceArtifactMissing = "SOURCE_ARTIFACT_MISSING";

    // FR-336, FR-337 (0.8.0): schedule and webhook triggers (the host's values).
    public const string ScheduleInvalid = "SCHEDULE_INVALID";
    public const string TriggerNotSupported = "TRIGGER_NOT_SUPPORTED";
    public const string WebhookSignatureInvalid = "WEBHOOK_SIGNATURE_INVALID";
    public const string WebhookReplay = "WEBHOOK_REPLAY";

    /// <summary>FR-345, §4.65, §6 (job failure): a fan-out branch's rendered input held a sibling branch's output.</summary>
    public const string FanoutIsolationBroken = "FANOUT_ISOLATION_BROKEN";

    /// <summary>FR-349, §4.67, §6: a variant choice outside <c>v1…vn</c> (a job failure for an agent selector; 400 on a
    /// <c>variant_select</c> gate's approve).</summary>
    public const string VariantChoiceInvalid = "VARIANT_CHOICE_INVALID";

    /// <summary>FR-350, §6: a validator agent's answer isn't valid JSON matching the verdict schema (a job failure).</summary>
    public const string ValidatorInvalidOutput = "VALIDATOR_INVALID_OUTPUT";

    /// <summary>FR-355, §4.68, §6: a map stage's source has more than <c>max_items</c> elements; the stage fails and no item
    /// runs (a job failure, not HTTP).</summary>
    public const string MapTooManyItems = "MAP_TOO_MANY_ITEMS";

    /// <summary>FR-359, §4.73, §6: a destructive tool call's saved tool loop state (redacted) would exceed 1 MB; the stage
    /// fails (a job failure, not HTTP).</summary>
    public const string ToolStateTooLarge = "TOOL_STATE_TOO_LARGE";

    /// <summary>FR-360, §6: an <c>external_action</c> gate was rejected (or timed out) and the stage declares no
    /// <c>on_reject</c>; the stage fails (a job failure, not HTTP).</summary>
    public const string ExternalActionRejected = "EXTERNAL_ACTION_REJECTED";

    /// <summary>FR-374, §4.83, §6 (409): the run has no prediction to score for a declared outcome (no completed target
    /// stage, or its prediction is missing or outside [0, 1]).</summary>
    public const string OutcomeTargetMissing = "OUTCOME_TARGET_MISSING";

    /// <summary>FR-443, §4.101, §6 (409, 1.0.0): the pipeline can't run on this kind of project (a non-SDLC pipeline on an SDLC
    /// project or on an engine project bound to another pack; the SDLC pipeline on an engine project).</summary>
    public const string ProjectKindMismatch = "PROJECT_KIND_MISMATCH";

    /// <summary>FR-452, §4.103, §6 (409, 1.0.0): a count or size limit of a user pack was reached; the detail names it.</summary>
    public const string LimitExceeded = "LIMIT_EXCEEDED";

    /// <summary>FR-479, §4.103, §6 (409, 1.0.0): the pack slug is in use or reserved.</summary>
    public const string PackSlugTaken = "PACK_SLUG_TAKEN";

    /// <summary>FR-61, FR-479, §6 (400): a version isn't <c>MAJOR.MINOR.PATCH</c> (a pack version also takes no pre-release
    /// or build tag, §4.104). Declared here from 1.0.0 because the platform's pack rules return it too.</summary>
    public const string VersionInvalid = "VERSION_INVALID";

    /// <summary>FR-61, FR-479, §6 (409): the version isn't greater than the released one (a pack: than every version it
    /// has published, §4.104).</summary>
    public const string VersionNotGreater = "VERSION_NOT_GREATER";

    /// <summary>FR-481, §6 (409, 1.0.0): the pack or the version a run asks for is withdrawn or doesn't exist.</summary>
    public const string PackVersionUnavailable = "PACK_VERSION_UNAVAILABLE";

    /// <summary>FR-486, §4.108, §6 (409, 1.0.0): the listing is unlisted, so new access isn't given.</summary>
    public const string PackNotListed = "PACK_NOT_LISTED";

    /// <summary>FR-486, FR-487, §4.109, §6 (403, 1.0.0): the pack's publisher blocked this app.</summary>
    public const string AccessBlocked = "ACCESS_BLOCKED";

    /// <summary>FR-481, FR-487, §4.109, §4.111, §6 (403, 1.0.0): the app's access to the pack has ended (removed, blocked,
    /// revoked, or the pack withdrawn).</summary>
    public const string AccessRevoked = "ACCESS_REVOKED";

    /// <summary>FR-473, §4.111, §6 (403, 1.0.0): the developer app is disabled or deleted (the consumer API's check 2).</summary>
    public const string AppDisabled = "APP_DISABLED";

    /// <summary>FR-490, §4.111, §6 (403, 1.0.0): the access token lacks the workflow's scope <c>pack:&lt;slug&gt;</c>.</summary>
    public const string InsufficientScope = "INSUFFICIENT_SCOPE";

    /// <summary>FR-492, §4.113, §6 (409, 1.0.0): the <c>Idempotency-Key</c> was used by this app in the last 24 hours with a
    /// different request body.</summary>
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";

    /// <summary>FR-492, §4.112, §4.113, §6 (429, 1.0.0): an app's run or workspace quota was reached; the detail names it.</summary>
    public const string QuotaExceeded = "QUOTA_EXCEEDED";

    /// <summary>FR-79, FR-497, §6 (403): a binding names someone else's connection (declared here from 1.0.0 because the
    /// platform's app LLM binding rules return it too).</summary>
    public const string CredentialNotOwner = "CREDENTIAL_NOT_OWNER";

    /// <summary>FR-466, FR-479, §6 (409, 1.0.0): the pack has validation errors, so it can't run or be published; the
    /// details list the diagnostics.</summary>
    public const string PackInvalid = "PACK_INVALID";

    /// <summary>FR-462, §4.103, §6 (400, 1.0.0): a pack upload failed one or more checks; the problem lists every one as
    /// <c>problems: [{ path, message }]</c> and nothing is changed.</summary>
    public const string ImportInvalid = "IMPORT_INVALID";

    /// <summary>FR-456, FR-457, §4.107, §6 (400 on a tool test; a stage error at run time, 1.0.0): a tool call targeted an
    /// address that isn't allowed (not public, a denied host); no request was sent.</summary>
    public const string ToolCallBlocked = "TOOL_CALL_BLOCKED";

    /// <summary>FR-456, §4.107, §6 (a tool result, not HTTP, 1.0.0): the tool's response was over 256 KB.</summary>
    public const string ToolResponseTooLarge = "TOOL_RESPONSE_TOO_LARGE";

    /// <summary>FR-455, §4.122 (409 on a tool test; a stage error at run time): a call needs a pack secret that has no value,
    /// or whose value isn't confirmed for the request's host. Nothing was sent.</summary>
    public const string SecretRequired = "SECRET_REQUIRED";

    /// <summary>FR-516, §6 (a stage error, not HTTP, 1.0.0): a data source's request answered with a status it lists as
    /// "not found".</summary>
    public const string FetchNotFound = "FETCH_NOT_FOUND";

    /// <summary>FR-516, §6 (a stage error, not HTTP, 1.0.0): a data source timed out, failed after its retries, was too large
    /// or wasn't JSON.</summary>
    public const string FetchUnavailable = "FETCH_UNAVAILABLE";

    /// <summary>FR-510, FR-521, §4.117, §6 (a finding in a check; a stage error in a computation or data source, not HTTP,
    /// 1.0.0): a formula failed at run time (arithmetic on a non-number, division by zero, a macro on a non-list).</summary>
    public const string FormulaEval = "FORMULA_EVAL";

    /// <summary>FR-510, FR-521, §4.117, §6 (a finding or a stage error, not HTTP, 1.0.0): a formula exceeded a bound (size,
    /// depth, steps, string or result size, the <c>matches</c> pattern cap or timeout).</summary>
    public const string FormulaLimit = "FORMULA_LIMIT";

    /// <summary>FR-618 (1.1.0), §4.129, §6 (a stage error, not HTTP): a template rule couldn't be filled in (a list or map
    /// inserted, a condition that isn't true or false, a formula error, or a limit: output over 1 MB, an <c>each</c> over
    /// 10,000 items, the step budget). The stage fails.</summary>
    public const string RenderFailed = "RENDER_FAILED";
}
