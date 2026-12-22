/** FR-436: the error codes and their generic copy. Import from `@/lib/errors`, never from here. */

/** SPEC §6 GITLAB_RATE_LIMITED / BITBUCKET_RATE_LIMITED: "{host} is rate limiting requests. Tevrin will retry." */
function hostJobRateLimited(host: string): string {
  return `${host} is rate limiting requests. Tevrin will retry.`;
}

/**
 * SPEC §6 UPSTREAM_RATE_LIMITED for a Git host ("{provider} is rate limiting requests. Try again in a few minutes."),
 * optionally saying what didn't happen ("Nothing was created"). errorMessage() swaps "in a few minutes" for the
 * Retry-After wait in the contexts listed in `retryAfterContexts`.
 */
export function hostRateLimited(host: string, outcome?: string): string {
  return outcome
    ? `${host} is rate limiting requests. ${outcome}; try again in a few minutes.`
    : `${host} is rate limiting requests. Try again in a few minutes.`;
}

/**
 * The ONE place that maps API `errorCode`s to user copy (CLAUDE.md rule 4). Mirrors
 * backend/src/Tevrin.Domain/Common/ErrorCodes.cs (endpoint codes and agent-run codes; Guardian codes are separate). The engine
 * codes are declared in backend/src/Tevrin.Engine.Domain/Common/EngineErrorCodes.cs and re-exported there (FR-434).
 */
export const errorMessages = {
  // Common
  VALIDATION: "Some fields need attention.",
  UNAUTHENTICATED: "Your session has ended. Sign in again to continue.",
  FORBIDDEN: "You don't have permission to do that.",
  NOT_FOUND:
    "We couldn't find that. It may have been deleted, or you may not have access.",
  CONFLICT: "Someone else changed this at the same time. Reload and try again.",
  ANTIFORGERY: "Your security token expired. Reload the page and try again.",
  // Accounts and members
  EMAIL_TAKEN: "An account with this email already exists. Sign in instead.",
  // FR-589 (1.1.0), §6: a profile picture the server refused (`reason` says why; avatarErrorMessage adds it).
  AVATAR_INVALID: "Use a JPEG, PNG or WebP picture up to 2 MB.",
  INVALID_CREDENTIALS: "The email or password is incorrect.",
  GITHUB_AUTH_FAILED: "GitHub sign-in didn't complete. Try again.",
  // FR-535, FR-538 (1.0.0): the OpenID Connect callback or a Git-host link completion failed (`/login?error=`).
  SIGN_IN_FAILED: "We couldn't sign you in. Try again.",
  USER_NOT_FOUND: "No user with that email exists.",
  LAST_OWNER: "A project needs at least one Owner. Add another Owner first.",
  // Lifecycle, gates, artifacts
  PHASE_PRECONDITION_FAILED:
    "The project isn't ready to move to the next phase yet.",
  GATE_PENDING: "An approval gate is waiting for a decision.",
  BUDGET_EXCEEDED:
    "This project has used its token budget — an Owner can raise it in Settings.",
  WRONG_PHASE: "That isn't available in the project's current phase.",
  ARTIFACT_NOT_DRAFT:
    "This draft can no longer be approved or rejected: it was already decided, or it is out of date because the project moved on since it was created.",
  ARTIFACT_LOCKED:
    "This artifact version is locked. Create a new version instead.",
  GATE_NOT_PENDING: "This gate has already been decided.",
  INVALID_DECISION: "That decision isn't valid for this gate.",
  DEFINITION_UNAVAILABLE:
    "This run uses a pipeline definition this version of Tevrin can't run. Ask an admin to check the deployment.",
  REFINEMENT_IN_PROGRESS:
    "A refinement round is already queued or running. Wait for it to finish, then answer its questions.",
  // Review, release, rollback
  REVIEW_IN_PROGRESS: "A review is already running.",
  NOT_RELEASING:
    "The project isn't waiting to be released: it's not in the Release phase, or it was already released.",
  RELEASE_IN_PROGRESS:
    "A release is already queued or running. The page shows its outcome when it finishes.",
  MERGE_CONFLICT:
    "The project branch conflicts with the default branch, so it couldn't be merged. Resolve the conflict on the project branch, then retry the release.",
  INVALID_TARGET_VERSION:
    "You can't roll back to that checkpoint: pick a recorded checkpoint of the version in development, below the current one and not in the Release phase.",
  ROLLBACK_BLOCKED:
    "A rollback isn't possible while an execution step or agent run is in progress. Wait for it to finish (or pause execution), then try again.",
  RATE_LIMITED: "Too many attempts. Wait a moment and try again.",
  // Recorded on a failed release attempt, and returned when starting a version (FR-60, FR-61; replaces 0.1.0 TAG_CONFLICT)
  TAG_EXISTS: "A tag for this version already exists in the repository.",
  // Release versions (FR-60, FR-61)
  VERSION_INVALID: "Enter a version as MAJOR.MINOR.PATCH, for example 1.2.0.",
  VERSION_NOT_GREATER: "The version must be greater than the latest released version.",
  VERSION_IN_PROGRESS: "A version is already in development. Release it before starting another.",
  RELEASE_NOT_MERGED: "The latest release is waiting for its pull request to be merged. Merge it first.",
  NOT_RELEASED: "Release the current version before starting a new one.",
  // External services
  UPSTREAM_ERROR: "An external service (such as GitHub) failed or couldn't be reached. Try again in a moment.",
  // LLM connections (FR-78, FR-79)
  CREDENTIAL_INVALID:
    "The provider rejected this key. Check that you copied the whole key and that it is active, then try again.",
  CREDENTIAL_NOT_OWNER: "You can only bind one of your own connections. Add your own key under Connections.",
  // GitHub App and connections (FR-80–FR-86, §4.14)
  GITHUB_NOT_CONNECTED:
    "Connect your GitHub account first, under Connections → GitHub.",
  GITHUB_APP_NOT_INSTALLED:
    "The Tevrin GitHub App isn't installed there. Install it on the account or repository, then try again.",
  REPO_NAME_TAKEN: "A repository with this name already exists for that owner. Choose another name.",
  GITHUB_RATE_LIMITED: "GitHub's rate limit was reached. Wait a moment and try again.",
  GIT_ERROR: "Git or GitHub refused the operation.",
  // Deployment platforms (FR-87–FR-91, FR-144, §4.15, §6). `{platform}` is completed by errorMessage() from the
  // ProblemDetails `platform` extension, or by platformCopy() for a code recorded on a target or deployment.
  PLATFORM_GIT_NOT_CONNECTED: "{platform} can't see this repository. Connect it in {platform}, then verify again.",
  PLATFORM_PLAN_LIMIT: "Your {platform} plan doesn't allow this.",
  PLATFORM_ERROR: "{platform} returned an error. Try again later.",
  // Deployment groups (FR-187, FR-190, §6). DEPLOYMENT_GROUP_INVALID's `{reason}` is the ProblemDetails `reason`.
  DEPLOYMENT_GROUP_INVALID: "These parts can't share a {platform} project: {reason}.",
  PLATFORM_RESOURCE_EXISTS: "{platform} already has a project with that name. Link it instead, or choose another name.",
  // A job code (FR-150, §6): the platform answered 429, so the deployment job backs off and retries.
  PLATFORM_RATE_LIMITED: "{platform} is rate limiting deployments. Tevrin will retry.",
  DEPLOYMENT_ACTION_UNSUPPORTED: "{platform} doesn't support this action.",
  DEPLOYMENT_NOT_CONFIGURED:
    "Deployment isn't set up for this project. An Owner can set up the deployment targets in Settings → Deployment.",
  INVALID_DEPLOYMENT: "Only a ready production deployment can be rolled back to.",
  DEPLOYMENT_TIMEOUT: "The deployment didn't finish within 30 minutes, so Tevrin stopped waiting for it.",
  // Import an existing repository (FR-73)
  TAG_NOT_FOUND: "That tag isn't in the repository. Pick another released version, or choose Never released.",
  RELEASE_CANCELLED: "A rollback cancelled this release before it ran.",
  // Recorded on a release attempt that was awaiting its merge (FR-65, §4.14). `{pr}` and `{host}` name the project's Git
  // host (FR-140): pass its terms to copyForCode(); without them the copy reads as GitHub.
  PR_CLOSED: "The {pr} was closed without merging. Reopen it on {host}, then retry.",
  MERGE_TIMEOUT:
    "The {pr} wasn't merged within 14 days, so Tevrin stopped waiting. Merge it on {host} or fix what blocks it, then retry the release.",
  // One-use links: approval links (FR-48) and, from 1.0.0, email verification links (FR-483). Each page words them in
  // its own context (`approvalLink`, `verifyEmailLink`).
  LINK_EXPIRED: "This link has expired.",
  LINK_USED: "This link has already been used.",
  // Engine run control and triggers (FR-330–FR-337, §6). SOURCE_ARTIFACT_MISSING's `{artifact}` is the artifact's title.
  RUN_CONTROLLED_BY_HOST: "This pipeline is run from its own pages, not from here.",
  RUN_ALREADY_ACTIVE: "This project already has a run in progress for this pipeline.",
  RUN_NOT_ACTIVE: "This run has already finished.",
  INPUT_INVALID: "Some input values aren't valid. Check the highlighted fields.",
  SOURCE_ARTIFACT_MISSING: "Lock a version of {artifact} before starting a run.",
  SCHEDULE_INVALID: "That schedule isn't valid. Check the cron expression and timezone.",
  TRIGGER_NOT_SUPPORTED: "This pipeline can't be started that way.",
  // Declared outcomes (0.9.0 FR-374): no completed target stage, or its prediction is missing or outside [0, 1].
  OUTCOME_TARGET_MISSING: "This run didn't get far enough to record that outcome.",
  // 1.0.0 §6, FR-443: a pipeline runs only on a project of the matching kind (§4.101).
  PROJECT_KIND_MISMATCH: "This pipeline can't run in this project.",
  // 1.0.0 §6, FR-452, FR-466: user pack limits, slugs and validation.
  LIMIT_EXCEEDED: "You've reached this pack's limit. Remove something first.",
  PACK_SLUG_TAKEN: "That name is taken. Choose another.",
  PACK_INVALID: "Fix the pipeline's errors first.",
  PACK_VERSION_UNAVAILABLE: "That version isn't available.",
  // 1.1.0 §6, FR-625, D-1.1.0-42: a project copy of an official pack can't be published, listed or exported (409).
  PACK_NOT_PUBLISHABLE: "This is an edited copy, so it can't be published.",
  // FR-462: the upload's problems[] follow this line in the UI.
  IMPORT_INVALID: "The file couldn't be imported.",
  // FR-456, FR-457, §4.107: a blocked tool call (400 on a tool test; a stage error at run time) and a tool result.
  TOOL_CALL_BLOCKED: "The tool tried to call an address that isn't allowed.",
  TOOL_RESPONSE_TOO_LARGE: "The tool's response was too large.",
  // FR-455, FR-524, §4.122 (409): a secret has no value, or isn't confirmed for the host it would be sent to. The §6 line
  // is the app workspace's; the pack builder words it for Owners in its own context (errors/packs.ts).
  SECRET_REQUIRED: "This workflow needs your own credentials. Add them under Apps → Access.",
  // 1.0.0 §6, FR-492, §4.113: an app's run start reused an idempotency key with another body (409), or reached a run or
  // workspace quota (429; the problem's reason names it: activeRuns, dailyRuns or workspaces).
  IDEMPOTENCY_CONFLICT: "This idempotency key was used for a different request.",
  QUOTA_EXCEEDED: "The app has reached its {quota} limit. Try again later.",
  // FR-473, §4.111 (403): the app is disabled or deleted (the consumer API's answer; shown on the app pages too).
  APP_DISABLED: "This app is disabled.",
  // 1.0.0 §6, FR-486, FR-487, §4.109: access requests and grants. ACCESS_REVOKED is the consumer API's answer once a grant
  // ends (removed, blocked, revoked or the pack withdrawn); it is shown on the app pages too.
  PACK_NOT_LISTED: "This workflow isn't accepting new apps.",
  ACCESS_BLOCKED: "The publisher has blocked this app.",
  ACCESS_REVOKED: "This app no longer has access to the workflow.",
  // 1.0.0 §6, FR-490, §4.111 (403, consumer API only): the access token lacks the workflow's scope pack:<slug>.
  INSUFFICIENT_SCOPE: "The access token doesn't include this workflow's scope.",
  // §6 "(API only)": returned to webhook callers (FR-337, §4.72), never shown in the app. The copy is for completeness.
  WEBHOOK_SIGNATURE_INVALID: "The webhook signature is missing, invalid or stale.",
  WEBHOOK_REPLAY: "This webhook delivery was already received.",
  // §6 job and run failure codes (not HTTP errors), shown on stage executions and in the timeline.
  FANOUT_ISOLATION_BROKEN:
    "A fan-out branch was stopped because its input contained another branch's output. Check the stage's context providers.",
  VARIANT_CHOICE_INVALID: "That isn't one of the stage's variants. Pick one of v1 to vn.",
  VALIDATOR_INVALID_OUTPUT:
    "The stage's validator agent didn't return a valid verdict, so the attempt failed. Check the validator's prompt and model.",
  MAP_TOO_MANY_ITEMS:
    "The map stage has more items than its max_items limit, so no item ran. Raise the limit or split the input.",
  TOOL_STATE_TOO_LARGE:
    "The agent's conversation grew past 1 MB while waiting for a tool approval, so the stage failed. Shorten its inputs or split the stage.",
  EXTERNAL_ACTION_REJECTED:
    "The external action was rejected, so nothing was sent and the stage failed.",
  // 1.0.0 §4.117, FR-510, FR-521: run-time formula errors (a check's finding, or a computation's or data source's stage error).
  FORMULA_EVAL: "A rule's formula couldn't be worked out. Check the rule with its examples on the Rules page.",
  FORMULA_LIMIT: "A rule's formula went over a size, step or time limit. Simplify the rule or its inputs.",
  // 1.1.0 §4.129, FR-618: a template rule couldn't be filled in (a stage error; the Rules page's live preview shows it too).
  RENDER_FAILED: "The document couldn't be built. Check the template and its inputs.",
  // 1.0.0 §6, FR-516: a data source's stage errors (a status listed as not found; a timeout, retries, size or non-JSON).
  FETCH_NOT_FOUND: "The data source didn't find what was asked for.",
  FETCH_UNAVAILABLE: "The data source couldn't be reached. Retry the stage.",
  // Market data adapters (0.9.0 FR-408, FR-419): stage errors of the forecasting and markets packs.
  MARKET_DATA_UNAVAILABLE: "Market data couldn't be loaded. Check the market data settings, then retry the stage.",
  MARKET_DATA_NOT_FOUND: "That market or symbol wasn't found.",
  // Agent runs (shown on run details)
  MISSING_INPUT: "The agent was missing a required input.",
  INVALID_PLAN: "The agent produced an invalid plan.",
  MISSING_SECTIONS:
    "The agent's specification was still missing required sections after a retry.",
  INVALID_OUTPUT: "The agent's reply couldn't be read, even after a retry.",
  // Spec and plan validation, repo tools (FR-71, FR-75, FR-76, §4.13)
  MISSING_REQUIREMENT_IDS:
    "The agent's specification still had functional requirements without an FR-n ID or a Given/When/Then acceptance criterion after a retry.",
  INVALID_REQUIREMENT_TAGS:
    "The agent's specification still had invalid requirement tags after a retry: every FR-n needs exactly one of [new], [changed], [unchanged] or [removed], at least one must be [new] or [changed], and [changed] or [removed] IDs must exist in the previous version's spec.",
  UNCOVERED_REQUIREMENTS:
    "Some new or changed requirements aren't covered by any plan step. This is a warning: the plan can still be approved.",
  AGENT_SCOPE:
    "Some plan steps declare files outside the paths their specialist agent owns. This is a warning: the plan can still be approved.",
  PLAN_ORDER:
    "Some plan steps break the stack's recommended order. This is a warning: the plan can still be approved.",
  PLAN_ONE_STEP_AT_A_TIME:
    "This plan's steps will run one at a time, even if the project allows more, because no step says which sections, files or shared resources it needs. This is a warning: the plan can still be approved.",
  MISSING_VERCEL_CONFIG:
    "This plan doesn't create vercel.json, so Vercel would deploy Tevrin branches automatically, on top of the deployments Tevrin makes. Add vercel.json to a step with git.deploymentEnabled set to { \"tevrin/**\": false, \"aide/**\": false }. This is a warning: the plan can still be approved.",
  TOOL_LIMIT:
    "The agent reached its repository tool limit (25 calls or 400 KB read per run) and answered with what it had read.",
  PROVIDER_NOT_CONFIGURED:
    "The project has no LLM connection bound for this provider, and system keys aren't allowed. An Owner can bind one of their connections in Settings → LLM.",
  PROVIDER_ERROR: "The model provider returned an error.",
  // FR-610 (§6): a chosen model is retired or the key can't use it. With the ProblemDetails `agents`, errorMessage() says
  // "{model} isn't available. Choose another model for {agent}." for each (llmRefusalMessage).
  MODEL_UNAVAILABLE: "A chosen model isn't available. Choose another model.",
  // FR-157, FR-159: a provider turned off on this server, or one the user can't use yet.
  LLM_PROVIDER_UNAVAILABLE: "This AI provider isn't available here. Choose another provider or add a connection.",
  // Restore (FR-58); the specific copy per `reason` is restoreNotAllowedMessage().
  RESTORE_NOT_ALLOWED: "This version can't be restored right now.",
  // FR-116: a stack composition breaks a compatibility rule. The map doesn't interpolate, so callers append the
  // ProblemDetails `violations[].reason` list themselves (M25 Stack UI).
  STACK_INCOMPATIBLE: "These stack choices don't work together.",
  // FR-117: the stack is pinned once the version's implementation plan is locked; the VCS layer is the repo's host.
  STACK_LOCKED:
    "The stack can't change after the implementation plan is locked. Start a new version to change it.",
  VCS_MISMATCH: "The version control choice must match the project's repository host.",
  // FR-124, FR-127: composed plan rules (a plan error, and a plan warning).
  STACK_CHANGE_UNPLANNED: "The plan must include work for the stack change.",
  UNDECLARED_GENERATED_FILE: "A file generated from this change isn't declared by any step.",
  // FR-118 and Git hosts (§6): no usable Git connection for the project or request.
  GIT_NOT_CONNECTED:
    "Connect your Git host account (or ask an Owner to re-bind the project) to continue.",
  // GitLab instances and connections (FR-130, FR-131, §6). Copy with a {host}, {missing} or {provider} is completed by
  // gitHostFailureMessage(), connectionScopeMessage() and the per-context overrides below.
  GIT_HOST_NOT_ALLOWED: "That address isn't allowed for a GitLab instance.",
  GIT_AUTH_FAILED: "Signing in with your Git host didn't complete. Try again.",
  CONNECTION_SCOPE_INSUFFICIENT: "This token is missing permissions Tevrin needs, or it is the wrong type of token.",
  UPSTREAM_RATE_LIMITED: "The service is rate limiting requests. Try again in a few minutes.",
  // FR-136 job codes (§6): the Git host rate limited a background job; it is re-queued for the reset.
  GITLAB_RATE_LIMITED: hostJobRateLimited("GitLab"),
  BITBUCKET_RATE_LIMITED: hostJobRateLimited("Bitbucket"),
  // FR-143, §6: GitHub Pages as a frontend host needs the App's Pages permission.
  PLATFORM_PERMISSION_MISSING:
    "The Tevrin GitHub App needs the Pages permission. Update it in GitHub settings, then accept it on each installation.",
  // Managed databases and migrations (FR-147, FR-152, FR-153, §4.21, §6). Job codes are recorded on a database card's
  // provisioning job or a migration run; `{detail}` is added by withJobDetail() when the job recorded a message.
  PREVIEW_DATABASE_DIVERGED:
    "The preview database has migrations this branch no longer has. Reset the preview database to continue.",
  // FR-148, §6 (409): the action can't run in the current state (e.g. a preview rollout or reset is running). errorMessage()
  // adds the server's reason: "This can't be done right now. {reason}".
  INVALID_STATE: "This can't be done right now. Wait for the running work to finish, then try again.",
  MIGRATION_FAILED: "A database migration failed.",
  MIGRATION_HISTORY_DIVERGED: "The database's migration history doesn't match the repository.",
  DATABASE_PROVISIONING_FAILED: "Creating the database failed.",
  DATABASE_PROVISIONING_TIMEOUT: "The database took too long to become available.",
  // Issue trackers (FR-165–FR-173, §6). `{tracker}`, `{detail}`, `{size}` and `{limit}` are completed by trackerCopy().
  TRACKER_SITE_NOT_ALLOWED: "Enter your Jira Cloud site, like acme.atlassian.net.",
  TRACKER_NOT_CONNECTED: "Connect {tracker} to do this.",
  TRACKER_PERMISSION_MISSING: "The Tevrin GitHub App needs the Issues permission. Update it in GitHub settings.",
  TRACKER_QUERY_INVALID: "{tracker} couldn't run that query: {detail}",
  TRACKER_RATE_LIMITED: "{tracker} is rate limiting requests. Tevrin will retry.",
  TRACKER_IMPORT_FAILED: "The import from {tracker} failed: {detail}",
  SOURCE_ITEMS_TOO_LARGE:
    "These items are too large for the AI model ({size} of {limit}). Remove some items or choose a larger model.",
  // FR-172: a spec warning, never a failure (D-V5-6).
  UNCOVERED_SOURCE_ITEMS:
    "Some imported items aren't cited by any requirement. This is a warning: the specification can still be approved.",
  // Stack inference (FR-178–FR-183, §6). STACK_PROFILE_INCOMPLETE's `{layers}` is completed by errorMessage() from the
  // ProblemDetails `details` (stackProfileIncompleteMessage).
  STACK_INFER_NO_CODE: "This repository has no code to analyse. Choose a stack instead.",
  STACK_PROFILE_INVALID: "The agent couldn't produce a valid stack profile. Run it again, or fill it in yourself.",
  STACK_PROFILE_INCOMPLETE: "Answer these before approving: {layers}.",
} as const satisfies Record<string, string>;

export type ErrorCode = keyof typeof errorMessages;

export const errorCodes = Object.keys(errorMessages) as ErrorCode[];
