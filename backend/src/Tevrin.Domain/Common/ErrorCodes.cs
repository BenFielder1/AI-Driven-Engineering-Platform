using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Common;

/// <summary>
/// Every <c>errorCode</c> from SPEC.md §6 (and the FRs), in one place so the backend, the spec and the
/// frontend's copy table stay aligned. Guardian violation codes (§4.6) are listed separately: they are
/// recorded on steps, not returned as HTTP errors. FR-434 (1.0.0): the engine's codes are declared once, in
/// <see cref="EngineErrorCodes"/>, and re-exported here under the same names (<c>FR434_*</c> tests).
/// </summary>
public static class ErrorCodes
{
    // Common (every route)
    public const string Validation = EngineErrorCodes.Validation;
    public const string Unauthenticated = EngineErrorCodes.Unauthenticated;
    public const string Forbidden = EngineErrorCodes.Forbidden;
    public const string NotFound = EngineErrorCodes.NotFound;
    public const string Conflict = EngineErrorCodes.Conflict;

    /// <summary>A cookie-authenticated mutation without a valid <c>X-XSRF-TOKEN</c> header (§8 antiforgery).</summary>
    public const string Antiforgery = "ANTIFORGERY";

    // Accounts and members
    public const string EmailTaken = "EMAIL_TAKEN";
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string GitHubAuthFailed = "GITHUB_AUTH_FAILED";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string LastOwner = "LAST_OWNER";

    // Lifecycle, gates, artifacts
    public const string PhasePreconditionFailed = EngineErrorCodes.PhasePreconditionFailed;
    public const string GatePending = EngineErrorCodes.GatePending;
    public const string BudgetExceeded = EngineErrorCodes.BudgetExceeded;
    public const string WrongPhase = EngineErrorCodes.WrongPhase;
    public const string ArtifactNotDraft = EngineErrorCodes.ArtifactNotDraft;
    public const string ArtifactLocked = EngineErrorCodes.ArtifactLocked;
    public const string GateNotPending = EngineErrorCodes.GateNotPending;
    public const string InvalidDecision = "INVALID_DECISION";

    /// <summary>FR-301, SPEC §6: the run's pinned pipeline definition names guards, handlers or tools this build doesn't register.</summary>
    public const string DefinitionUnavailable = EngineErrorCodes.DefinitionUnavailable;

    /// <summary>
    /// FR-58: an artifact version can't be restored now; the ProblemDetails <c>reason</c> says why
    /// (<see cref="RestoreReasons"/>).
    /// </summary>
    public const string RestoreNotAllowed = "RESTORE_NOT_ALLOWED";

    /// <summary>FR-27: a refinement round is already queued or running for the project.</summary>
    public const string RefinementInProgress = "REFINEMENT_IN_PROGRESS";

    // Review, release, rollback
    public const string ReviewInProgress = "REVIEW_IN_PROGRESS";
    public const string NotReleasing = "NOT_RELEASING";
    public const string ReleaseInProgress = "RELEASE_IN_PROGRESS";
    public const string MergeConflict = "MERGE_CONFLICT";
    public const string InvalidTargetVersion = EngineErrorCodes.InvalidTargetVersion;
    public const string RollbackBlocked = "ROLLBACK_BLOCKED";
    public const string RateLimited = "RATE_LIMITED";

    /// <summary>
    /// FR-61 (409 on <c>POST /versions</c>) and FR-64 (recorded on a failed release): the tag <c>&lt;tagPrefix&gt;&lt;version&gt;</c>
    /// already exists in the repository on a commit that doesn't hold the release; tags are never moved (replaces 0.1.0's
    /// <c>TAG_CONFLICT</c> and the <c>v&lt;N&gt;-aide.&lt;k&gt;</c> suffixes).
    /// </summary>
    public const string TagExists = "TAG_EXISTS";

    // Release versions (§4.10, FR-60–FR-66)

    /// <summary>FR-61: not <c>MAJOR.MINOR.PATCH[-prerelease]</c>.</summary>
    public const string VersionInvalid = "VERSION_INVALID";

    /// <summary>FR-61: not strictly greater than the released version (or the version already exists).</summary>
    public const string VersionNotGreater = "VERSION_NOT_GREATER";

    /// <summary>FR-61: a version is already in development.</summary>
    public const string VersionInProgress = "VERSION_IN_PROGRESS";

    /// <summary>FR-60: the latest release is waiting for its pull request to be merged (FR-65).</summary>
    public const string ReleaseNotMerged = "RELEASE_NOT_MERGED";

    /// <summary>FR-60: a new version needs the project to be released.</summary>
    public const string NotReleased = "NOT_RELEASED";

    /// <summary>An external service (the Git host) failed or couldn't be reached while serving the request (§6).</summary>
    public const string UpstreamError = "UPSTREAM_ERROR";

    /// <summary>
    /// FR-78: the LLM provider rejected the key (HTTP 401/403): returned (400) when a connection is saved, and recorded on a
    /// run that failed because the bound key was rejected (the connection is then marked <c>invalid</c>).
    /// </summary>
    public const string CredentialInvalid = "CREDENTIAL_INVALID";

    /// <summary>FR-79: an Owner tried to bind a connection that belongs to another user.</summary>
    public const string CredentialNotOwner = "CREDENTIAL_NOT_OWNER";

    // GitHub App and connections (FR-80–FR-86, §4.14)

    /// <summary>FR-81: the caller has no (valid) GitHub connection; connect under Account → Connections → GitHub.</summary>
    public const string GitHubNotConnected = "GITHUB_NOT_CONNECTED";

    /// <summary>
    /// FR-81, FR-82, FR-83: the Tevrin GitHub App isn't installed on the target owner or repository. The ProblemDetails
    /// carries an <c>installUrl</c> extension (the App's install link) when an App is registered.
    /// </summary>
    public const string GitHubAppNotInstalled = "GITHUB_APP_NOT_INSTALLED";

    /// <summary>FR-81: a repository with that name already exists for the owner.</summary>
    public const string RepoNameTaken = "REPO_NAME_TAKEN";

    /// <summary>
    /// §4.14: GitHub's rate limit for the token in use is exhausted. Returned as 429 with <c>Retry-After</c> (seconds until
    /// GitHub's reset); also recorded on a background job that gave up waiting.
    /// </summary>
    public const string GitHubRateLimited = "GITHUB_RATE_LIMITED";

    /// <summary>
    /// FR-73 (400 on <c>POST /api/projects</c> with <c>source: import</c>): the "currently released version" tag the wizard
    /// sent doesn't exist in the repository (checked against its tags, case-sensitively).
    /// </summary>
    public const string TagNotFound = "TAG_NOT_FOUND";

    // Deployments (FR-87–FR-91, FR-143–FR-146, §4.15, §4.20; D-V4-4 renamed the Vercel-specific codes)

    /// <summary>
    /// FR-144 (409, replaces <c>VERCEL_GIT_NOT_CONNECTED</c>): the platform's Git integration can't access the project's
    /// repository. The ProblemDetails carries <c>platform</c> and, when known, <c>installUrl</c> (the platform's install or
    /// connect link).
    /// </summary>
    public const string PlatformGitNotConnected = "PLATFORM_GIT_NOT_CONNECTED";

    /// <summary>FR-144 (409, replaces <c>VERCEL_PLAN_LIMIT</c>): the platform's plan doesn't allow it (e.g. Vercel Hobby with an
    /// organisation-owned repository). The ProblemDetails carries <c>platform</c>.</summary>
    public const string PlatformPlanLimit = "PLATFORM_PLAN_LIMIT";

    /// <summary>FR-90 (409 on <c>POST /deployments/preview</c>): the project has no deployment settings (no provider bound).</summary>
    public const string DeploymentNotConfigured = "DEPLOYMENT_NOT_CONFIGURED";

    /// <summary>FR-150, §6 (409): the provider can't roll back or promote (e.g. GitHub Pages, §4.20 capabilities).</summary>
    public const string DeploymentActionUnsupported = "DEPLOYMENT_ACTION_UNSUPPORTED";

    /// <summary>FR-91 (409 on promote): only a <c>ready</c> production deployment can be promoted.</summary>
    public const string InvalidDeployment = "INVALID_DEPLOYMENT";

    /// <summary>§4.15 (recorded on a deployment, not returned by an endpoint): still not finished after the 30-minute poll ceiling.</summary>
    public const string DeploymentTimeout = "DEPLOYMENT_TIMEOUT";

    /// <summary>FR-90, FR-91, §6 (replaces <c>VERCEL_ERROR</c>): the platform reported the build or deployment as failed, or
    /// refused a request (recorded on a deployment with the message and build-log tail); as an endpoint answer (502), a
    /// platform API failure, or a provider Tevrin can't call for real yet ("not supported yet").</summary>
    public const string PlatformError = "PLATFORM_ERROR";

    /// <summary>FR-165 (400): the Jira site isn't <c>*.atlassian.net</c>; nothing was fetched.</summary>
    public const string TrackerSiteNotAllowed = "TRACKER_SITE_NOT_ALLOWED";

    /// <summary>FR-169, FR-173 (409): no usable connection for that tracker.</summary>
    public const string TrackerNotConnected = "TRACKER_NOT_CONNECTED";

    /// <summary>FR-167 (409): the Tevrin GitHub App lacks Issues: read. The ProblemDetails carries the App settings link (<c>installUrl</c>).</summary>
    public const string TrackerPermissionMissing = "TRACKER_PERMISSION_MISSING";

    /// <summary>FR-169 (400): the tracker refused the native query; the title holds its message.</summary>
    public const string TrackerQueryInvalid = "TRACKER_QUERY_INVALID";

    /// <summary>FR-170 (job code): a rate limit during an import; the job waits without using an attempt.</summary>
    public const string TrackerRateLimited = "TRACKER_RATE_LIMITED";

    /// <summary>FR-170 (job code): an import ended without a snapshot.</summary>
    public const string TrackerImportFailed = "TRACKER_IMPORT_FAILED";

    /// <summary>§4.26 (400, and job and run code): over an import limit.</summary>
    public const string SourceItemsTooLarge = "SOURCE_ITEMS_TOO_LARGE";

    /// <summary>FR-172 (spec warning, never a failure): imported, not-done items that no requirement cites.</summary>
    public const string UncoveredSourceItems = "UNCOVERED_SOURCE_ITEMS";

    /// <summary>FR-178 (400): stack inference was asked for on a repository (or version base) with no code.</summary>
    public const string StackInferNoCode = "STACK_INFER_NO_CODE";

    /// <summary>FR-180 (run code): the Stack Analyst's profile failed validation twice (the reply and its corrective re-run).</summary>
    public const string StackProfileInvalid = "STACK_PROFILE_INVALID";

    /// <summary>FR-181 (409): a <c>stack_profile</c> with unresolved layers (unknown, conflict, or unsupported without "No stack") can't be approved; details list the layers.</summary>
    public const string StackProfileIncomplete = "STACK_PROFILE_INCOMPLETE";

    /// <summary>FR-187, FR-191 (400): the parts or provider don't form this deployment group.</summary>
    public const string DeploymentGroupInvalid = "DEPLOYMENT_GROUP_INVALID";

    /// <summary>FR-190, FR-192 (409, also on a part or group from the job): the project name already exists in the workspace.</summary>
    public const string PlatformResourceExists = "PLATFORM_RESOURCE_EXISTS";

    /// <summary>FR-42, FR-43 (recorded on a failed release): Git or GitHub refused the merge, tag or push for good.</summary>
    public const string GitError = "GIT_ERROR";

    /// <summary>FR-44 (recorded on a release): a rollback cancelled the release before it ran.</summary>
    public const string ReleaseCancelled = "RELEASE_CANCELLED";

    /// <summary>
    /// FR-65, §4.14 (recorded on a release attempt, not returned by an endpoint): the PR stayed unmerged for the whole merge
    /// poll (14 days). The project stays in <c>release</c>; an Owner can retry with <c>POST /release</c>.
    /// </summary>
    public const string MergeTimeout = "MERGE_TIMEOUT";

    /// <summary>
    /// FR-65 (recorded on a release attempt, not returned by an endpoint): the PR was closed without being merged while the
    /// release was awaiting its merge. The project stays in <c>release</c>; an Owner can reopen it on GitHub and retry.
    /// </summary>
    public const string PrClosed = "PR_CLOSED";

    // Approval links
    public const string LinkExpired = "LINK_EXPIRED";
    public const string LinkUsed = "LINK_USED";

    // Agent runs (recorded on the run, not returned by an endpoint)
    public const string MissingInput = EngineErrorCodes.MissingInput;

    /// <summary>
    /// FR-29: a plan breaks the plan rules. Recorded on a plan generator run whose corrective re-run is still invalid, and
    /// returned (400) when a human-edited plan draft (FR-18) or a plan being approved (FR-30) is invalid.
    /// </summary>
    public const string InvalidPlan = "INVALID_PLAN";

    /// <summary>FR-28: the spec generator's output still misses required sections after its corrective re-run.</summary>
    public const string MissingSections = "MISSING_SECTIONS";

    /// <summary>
    /// FR-75, D-V2-13: the spec generator's output has a functional requirement without an <c>FR-n</c> ID or without a
    /// Given/When/Then acceptance criterion (every offender in the details), still after its corrective re-run. Recorded
    /// on the run, like <see cref="MissingSections"/>.
    /// </summary>
    public const string MissingRequirementIds = "MISSING_REQUIREMENT_IDS";

    /// <summary>
    /// §4.13: an iteration spec's requirement tags are invalid (an <c>FR-n</c> without exactly one of <c>[new]</c>,
    /// <c>[changed]</c>, <c>[unchanged]</c>, <c>[removed]</c>; no <c>[new]</c>/<c>[changed]</c> at all; or a
    /// <c>[changed]</c>/<c>[removed]</c> ID that isn't in the baseline spec), still after the corrective re-run. Recorded on the run.
    /// </summary>
    public const string InvalidRequirementTags = "INVALID_REQUIREMENT_TAGS";

    /// <summary>
    /// FR-76, §4.13 (a <b>warning</b>, never blocking): an iteration plan's steps don't cover (<c>covers</c>) every
    /// <c>[new]</c>/<c>[changed]</c> requirement; the missing IDs are in the details.
    /// </summary>
    public const string UncoveredRequirements = "UNCOVERED_REQUIREMENTS";

    /// <summary>
    /// FR-76, §4.11 (a <b>warning</b>, never blocking): a plan step declares files outside its specialist agent's owned
    /// paths; each offending step and file is in the details.
    /// </summary>
    public const string AgentScope = "AGENT_SCOPE";

    /// <summary>
    /// §4.11, §4.12 (a <b>warning</b>, never blocking): a <i>soft</i> pack ordering rule is broken (e.g. a
    /// <c>lib/&lt;domain&gt;</c> step after an <c>app/**</c> step); hard ordering rules are <see cref="InvalidPlan"/>.
    /// </summary>
    public const string PlanOrder = "PLAN_ORDER";

    /// <summary>
    /// FR-117, FR-124 (a plan <b>error</b>, recorded on the plan generator run like <see cref="InvalidPlan"/>): a stack change
    /// has no step assigned to a changed layer's specialist; each missing layer is in the details.
    /// </summary>
    public const string StackChangeUnplanned = "STACK_CHANGE_UNPLANNED";

    /// <summary>
    /// FR-127 (a <b>warning</b>, never blocking): a step changes the API under the backend but neither it nor a later step
    /// declares the generated contract file (e.g. <c>backend/openapi/api.json</c>); each step is in the details.
    /// </summary>
    public const string UndeclaredGeneratedFile = "UNDECLARED_GENERATED_FILE";

    /// <summary>
    /// FR-89 (a <b>warning</b>, never blocking): the version's stack deploys to Vercel, the base commit has no
    /// <c>vercel.json</c> and no plan step declares one, so nothing would stop Vercel's automatic deploys of <c>aide/**</c>.
    /// </summary>
    public const string MissingVercelConfig = "MISSING_VERCEL_CONFIG";

    /// <summary>
    /// FR-71: a repo tool call beyond the run's limits (25 calls, 400 KB read); returned to the agent as the tool result,
    /// which must then answer with what it has. Unsafe tool paths reuse <see cref="Guardian.UnsafePath"/> (<c>UNSAFE_PATH</c>).
    /// </summary>
    public const string ToolLimit = EngineErrorCodes.ToolLimit;

    /// <summary>FR-27: an agent's structured (JSON) output could not be read, even after its corrective re-run.</summary>
    public const string InvalidOutput = "INVALID_OUTPUT";

    /// <summary>FR-22: the run's provider needs an API key and neither the project nor the system has one; never called.</summary>
    public const string ProviderNotConfigured = EngineErrorCodes.ProviderNotConfigured;

    /// <summary>FR-25: the provider failed (status, timeout or unreadable response); transient ones are retried first.</summary>
    public const string ProviderError = EngineErrorCodes.ProviderError;

    /// <summary>
    /// FR-157, FR-159: the LLM provider is disabled on this deployment (<c>Llm:Providers:&lt;P&gt;:Enabled=false</c>) or not
    /// usable by the caller (no allowed system key and no connection). Returned (400) on project create and
    /// <c>PATCH …/settings/llm</c>, and recorded as the failure code of an agent run whose project is bound to a disabled provider.
    /// </summary>
    public const string LlmProviderUnavailable = "LLM_PROVIDER_UNAVAILABLE";

    /// <summary>
    /// FR-116, §4.17: a composition breaks a compatibility rule (400); the ProblemDetails <c>violations</c> extension lists
    /// each <c>{layer, option, rule, reason}</c>.
    /// </summary>
    public const string StackIncompatible = "STACK_INCOMPATIBLE";

    /// <summary>
    /// FR-117 (409 on <c>PUT /api/projects/:id/stack</c>): the version's first implementation plan is locked (or nothing is
    /// in development), so its stack can't change; a new version can change it.
    /// </summary>
    public const string StackLocked = "STACK_LOCKED";

    /// <summary>
    /// FR-117, §4.17 R5 (400 on project create and <c>PUT /api/projects/:id/stack</c>): the composition's VCS layer isn't
    /// the host of the project's repository.
    /// </summary>
    public const string VcsMismatch = "VCS_MISMATCH";

    /// <summary>
    /// §6 (409, e.g. <c>POST /api/stack/detect</c>): no usable Git connection for the request (for GitHub: the caller has no
    /// valid GitHub connection).
    /// </summary>
    public const string GitNotConnected = "GIT_NOT_CONNECTED";

    /// <summary>
    /// FR-130, §8 (400 when an Admin adds or changes a GitLab instance): the base URL fails the SSRF guard (not https without
    /// <c>allow_insecure_http</c>, or a loopback, link-local, metadata, unspecified or — with
    /// <c>GitLab:AllowPrivateNetworks=false</c> — private address).
    /// </summary>
    public const string GitHostNotAllowed = "GIT_HOST_NOT_ALLOWED";

    /// <summary>
    /// FR-131, FR-134 (a redirect, <c>?error=GIT_AUTH_FAILED&amp;reason=…</c>): a GitLab or Bitbucket OAuth flow failed or was
    /// denied (state, token exchange, identity, or account rules).
    /// </summary>
    public const string GitAuthFailed = "GIT_AUTH_FAILED";

    /// <summary>
    /// FR-131, FR-134, §3.8 (400): a pasted token is missing scopes (listed in <c>details</c>) or is the wrong token type.
    /// Nothing is saved.
    /// </summary>
    public const string ConnectionScopeInsufficient = "CONNECTION_SCOPE_INSUFFICIENT";

    /// <summary>§6 (429, with <c>Retry-After</c> when known): a Git host or platform is rate limiting Tevrin's requests (e.g. the
    /// GitLab.com project-creation limit, FR-132).</summary>
    public const string UpstreamRateLimited = "UPSTREAM_RATE_LIMITED";

    /// <summary>
    /// §6 job code (FR-136, §4.19): GitLab rate limited a background job's request (429). The job is re-queued for the reset
    /// (<c>Retry-After</c> or <c>RateLimit-Reset</c>) without counting an attempt.
    /// </summary>
    public const string GitLabRateLimited = "GITLAB_RATE_LIMITED";

    /// <summary>
    /// §6 job code (FR-136, §4.19): Bitbucket (429), or Tevrin's per-connection budget of 900 requests an hour, held back a
    /// background job's request. The job is re-queued for the wait (<c>Retry-After</c>, else five minutes, or the bucket's
    /// refill) without counting an attempt.
    /// </summary>
    public const string BitbucketRateLimited = "BITBUCKET_RATE_LIMITED";

    /// <summary>
    /// §6 job code (FR-149, §4.20): a deployment platform rate limited a background job (429), or Tevrin's own limit held it
    /// back before calling (Netlify: 3 deploys a minute and 100 a day per account). The job waits for <c>Retry-After</c> (or
    /// the limit's window) without counting an attempt.
    /// </summary>
    public const string PlatformRateLimited = "PLATFORM_RATE_LIMITED";

    /// <summary>
    /// FR-143, §6 (409 when an Owner sets up a GitHub Pages target): the Tevrin GitHub App (or its installation) lacks the
    /// Pages permission. The ProblemDetails carries <c>platform</c> and the App settings link (<c>installUrl</c>).
    /// </summary>
    public const string PlatformPermissionMissing = "PLATFORM_PERMISSION_MISSING";

    /// <summary>FR-152, §4.21 (job code): provisioning or linking a managed database failed; recorded on the database card.</summary>
    public const string DatabaseProvisioningFailed = "DATABASE_PROVISIONING_FAILED";

    /// <summary>FR-152, §4.21 (job code): the database wasn't available within 10 minutes of polling.</summary>
    public const string DatabaseProvisioningTimeout = "DATABASE_PROVISIONING_TIMEOUT";

    /// <summary>FR-153, §4.21 (job code): a migration file failed to apply (its transaction rolled back).</summary>
    public const string MigrationFailed = "MIGRATION_FAILED";

    /// <summary>FR-153, §4.21 (job code): a recorded migration version's file changed or disappeared from the repository.</summary>
    public const string MigrationHistoryDiverged = "MIGRATION_HISTORY_DIVERGED";

    /// <summary>FR-147, FR-148 (409): the preview database has migrations the branch no longer has; reset it to continue.</summary>
    public const string PreviewDatabaseDiverged = "PREVIEW_DATABASE_DIVERGED";

    /// <summary>FR-148, §6 (409): the action can't run in the current state, e.g. a preview database reset while a preview rollout runs.</summary>
    public const string InvalidState = "INVALID_STATE";

    /// <summary>FR-330, §6 (409): the pipeline's runs are started and moved by its own pages (<c>RunControl.Host</c>).</summary>
    public const string RunControlledByHost = EngineErrorCodes.RunControlledByHost;

    /// <summary>FR-331, §6 (409): the project already has an active run of this pipeline.</summary>
    public const string RunAlreadyActive = EngineErrorCodes.RunAlreadyActive;

    /// <summary>FR-333, §6 (409): the run has finished.</summary>
    public const string RunNotActive = EngineErrorCodes.RunNotActive;

    /// <summary>FR-331, FR-335, §6 (400): the input doesn't match its schema (details list the paths).</summary>
    public const string InputInvalid = EngineErrorCodes.InputInvalid;

    /// <summary>§6 (409): a project-wide artifact the run needs has no locked version.</summary>
    public const string SourceArtifactMissing = EngineErrorCodes.SourceArtifactMissing;

    /// <summary>FR-443, §4.101, §6 (409): the pipeline can't run on this kind of project.</summary>
    public const string ProjectKindMismatch = EngineErrorCodes.ProjectKindMismatch;

    /// <summary>FR-452, §4.103, §6 (409): a user pack's count or size limit was reached; the detail names it.</summary>
    public const string LimitExceeded = EngineErrorCodes.LimitExceeded;

    /// <summary>FR-473, §4.111, §6 (403): the developer app is disabled or deleted (the consumer API's check 2).</summary>
    public const string AppDisabled = "APP_DISABLED";

    /// <summary>FR-479, §4.103, §6 (409): the pack slug is in use or reserved.</summary>
    public const string PackSlugTaken = EngineErrorCodes.PackSlugTaken;

    /// <summary>FR-466, FR-479, §6 (409): the pack has validation errors, so it can't run or be published.</summary>
    public const string PackInvalid = EngineErrorCodes.PackInvalid;

    /// <summary>FR-462, §4.103, §6 (400): a pack upload failed one or more checks; <c>problems[]</c> lists them.</summary>
    public const string ImportInvalid = EngineErrorCodes.ImportInvalid;

    /// <summary>FR-456, FR-457, §4.107, §6 (400 on a tool test; a stage error at run time): a tool call targeted an address
    /// that isn't allowed.</summary>
    public const string ToolCallBlocked = EngineErrorCodes.ToolCallBlocked;

    /// <summary>FR-456, §4.107, §6 (a tool result, not HTTP): the tool's response was over 256 KB.</summary>
    public const string ToolResponseTooLarge = EngineErrorCodes.ToolResponseTooLarge;

    /// <summary>FR-455, FR-524, §4.122, §6 (409): a needed secret has no value, or isn't confirmed for the request's host.</summary>
    public const string SecretRequired = EngineErrorCodes.SecretRequired;

    /// <summary>FR-336, §6 (400): bad cron or timezone.</summary>
    public const string ScheduleInvalid = EngineErrorCodes.ScheduleInvalid;

    /// <summary>FR-336, FR-337, §6 (409): the pipeline doesn't declare that trigger.</summary>
    public const string TriggerNotSupported = EngineErrorCodes.TriggerNotSupported;

    /// <summary>FR-337, §4.72, §6 (401, API only): a bad, missing or stale webhook signature.</summary>
    public const string WebhookSignatureInvalid = EngineErrorCodes.WebhookSignatureInvalid;

    /// <summary>FR-337, §4.72, §6 (409, API only): the delivery id was already received in the last 24 hours.</summary>
    public const string WebhookReplay = EngineErrorCodes.WebhookReplay;

    /// <summary>FR-345, §4.65, §6 (job and run failure, not HTTP): a fan-out branch's rendered input held a sibling
    /// branch's output.</summary>
    public const string FanoutIsolationBroken = EngineErrorCodes.FanoutIsolationBroken;

    /// <summary>FR-349, §4.67, §6: a variant choice outside <c>v1…vn</c>. An agent selector's fails its job (not HTTP); a
    /// <c>variant_select</c> gate's approve with one is refused (400).</summary>
    public const string VariantChoiceInvalid = EngineErrorCodes.VariantChoiceInvalid;

    /// <summary>FR-350, §6: a validator agent's answer isn't valid JSON matching the verdict schema; fails the attempt's
    /// job (not HTTP).</summary>
    public const string ValidatorInvalidOutput = EngineErrorCodes.ValidatorInvalidOutput;

    /// <summary>FR-355, §4.68, §6: a map stage's source has more than <c>max_items</c> elements; the stage fails and no item
    /// runs (a job failure, not HTTP).</summary>
    public const string MapTooManyItems = EngineErrorCodes.MapTooManyItems;

    /// <summary>FR-359, §4.73, §6: a destructive tool call's saved tool loop state (redacted) would exceed 1 MB; the stage
    /// fails (a job failure, not HTTP).</summary>
    public const string ToolStateTooLarge = EngineErrorCodes.ToolStateTooLarge;

    /// <summary>FR-360, §6: an <c>external_action</c> gate was rejected (or timed out) and the stage declares no
    /// <c>on_reject</c>; the stage fails (a job failure, not HTTP).</summary>
    public const string ExternalActionRejected = EngineErrorCodes.ExternalActionRejected;

    /// <summary>FR-374, §4.83, §6 (409): the run has no prediction to score for a declared outcome.</summary>
    public const string OutcomeTargetMissing = EngineErrorCodes.OutcomeTargetMissing;

    /// <summary>FR-516, §6 (a stage error, not HTTP): a data source's request answered with a status listed as not found.</summary>
    public const string FetchNotFound = EngineErrorCodes.FetchNotFound;

    /// <summary>FR-516, §6 (a stage error, not HTTP): a data source timed out, failed, was too large or wasn't JSON.</summary>
    public const string FetchUnavailable = EngineErrorCodes.FetchUnavailable;

    /// <summary>FR-510, FR-521, §4.117, §6 (a finding, or a stage error, not HTTP): a formula failed at run time.</summary>
    public const string FormulaEval = EngineErrorCodes.FormulaEval;

    /// <summary>FR-510, FR-521, §4.117, §6 (a finding, or a stage error, not HTTP): a formula exceeded a bound.</summary>
    public const string FormulaLimit = EngineErrorCodes.FormulaLimit;

    /// <summary>Execution Guardian violation codes (§4.6, D18).</summary>
    public static class Guardian
    {
        public const string SingleStep = "SINGLE_STEP";
        public const string FileLimit = "FILE_LIMIT";
        public const string DependencyOrder = "DEPENDENCY_ORDER";
        public const string PlanAlignment = "PLAN_ALIGNMENT";
        public const string ScopeCreep = "SCOPE_CREEP";
        public const string ProtectedPath = "PROTECTED_PATH";
        public const string UnsafePath = "UNSAFE_PATH";
        public const string DuplicatePath = "DUPLICATE_PATH";
        public const string SecretDetected = "SECRET_DETECTED";

        /// <summary>FR-257, §4.48: a build-fix step added a way to hide build or test errors, or deleted a test file.</summary>
        public const string BuildErrorsSuppressed = "BUILD_ERRORS_SUPPRESSED";

        public static IReadOnlyList<string> All { get; } =
            [SingleStep, FileLimit, DependencyOrder, PlanAlignment, ScopeCreep, ProtectedPath, UnsafePath, DuplicatePath, SecretDetected, BuildErrorsSuppressed];
    }

    private static readonly Dictionary<string, int> HttpStatus = new(StringComparer.Ordinal)
    {
        [Validation] = 400,
        [Unauthenticated] = 401,
        [Forbidden] = 403,
        [NotFound] = 404,
        [Conflict] = 409,
        [Antiforgery] = 403,
        [EmailTaken] = 409,
        [InvalidCredentials] = 401,
        [GitHubAuthFailed] = 400,
        [UserNotFound] = 404,
        [LastOwner] = 409,
        [PhasePreconditionFailed] = 409,
        [GatePending] = 409,
        [BudgetExceeded] = 409,
        [WrongPhase] = 409,
        [ArtifactNotDraft] = 409,
        [ArtifactLocked] = 409,
        [GateNotPending] = 409,
        [InvalidDecision] = 400,
        [DefinitionUnavailable] = 409,
        [RestoreNotAllowed] = 409,
        [RefinementInProgress] = 409,
        [InvalidPlan] = 400,
        [ReviewInProgress] = 409,
        [NotReleasing] = 409,
        [ReleaseInProgress] = 409,
        [MergeConflict] = 409,
        [InvalidTargetVersion] = 400,
        [RollbackBlocked] = 409,
        [RateLimited] = 429,
        [TagExists] = 409,
        [VersionInvalid] = 400,
        [VersionNotGreater] = 409,
        [VersionInProgress] = 409,
        [ReleaseNotMerged] = 409,
        [NotReleased] = 409,
        [TagNotFound] = 400,
        [CredentialInvalid] = 400,
        [CredentialNotOwner] = 403,
        [LlmProviderUnavailable] = 400,
        [StackIncompatible] = 400,
        [StackLocked] = 409,
        [VcsMismatch] = 400,
        [GitNotConnected] = 409,
        [GitHostNotAllowed] = 400,
        [GitAuthFailed] = 400,
        [ConnectionScopeInsufficient] = 400,
        [UpstreamRateLimited] = 429,
        [UpstreamError] = 502,
        [GitHubNotConnected] = 409,
        [GitHubAppNotInstalled] = 409,
        [RepoNameTaken] = 409,
        [GitHubRateLimited] = 429,
        [PlatformGitNotConnected] = 409,
        [PlatformPlanLimit] = 409,
        [PlatformError] = 502,
        [DeploymentGroupInvalid] = 400,
        [StackInferNoCode] = 400,
        [StackProfileIncomplete] = 409,
        [TrackerSiteNotAllowed] = 400,
        [TrackerNotConnected] = 409,
        [TrackerPermissionMissing] = 409,
        [TrackerQueryInvalid] = 400,
        [SourceItemsTooLarge] = 400,
        [PlatformResourceExists] = 409,
        [PlatformPermissionMissing] = 409,
        [DeploymentNotConfigured] = 409,
        [InvalidDeployment] = 409,
        [DeploymentActionUnsupported] = 409,
        [PreviewDatabaseDiverged] = 409,
        [InvalidState] = 409,
        [LinkExpired] = 410,
        [LinkUsed] = 409,
        [RunControlledByHost] = 409,
        [RunAlreadyActive] = 409,
        [RunNotActive] = 409,
        [InputInvalid] = 400,
        [SourceArtifactMissing] = 409,
        [ScheduleInvalid] = 400,
        [TriggerNotSupported] = 409,
        [WebhookSignatureInvalid] = 401,
        [WebhookReplay] = 409,
        [VariantChoiceInvalid] = 400,
        [OutcomeTargetMissing] = 409,
        [ProjectKindMismatch] = 409,
        [LimitExceeded] = 409,
        [AppDisabled] = 403,
        [PackSlugTaken] = 409,
        [PackInvalid] = 409,
        [ImportInvalid] = 400,
        [ToolCallBlocked] = 400,
        [SecretRequired] = 409,
    };

    /// <summary>Every code that an endpoint can return, with its HTTP status (SPEC §6).</summary>
    public static IReadOnlyDictionary<string, int> HttpStatusCodes => HttpStatus;

    /// <summary>The HTTP status for an endpoint error code; <c>null</c> for codes that are only recorded (runs, Guardian).</summary>
    public static int? StatusCodeFor(string code) => HttpStatus.TryGetValue(code, out var status) ? status : null;
}
