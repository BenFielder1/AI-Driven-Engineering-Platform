/**
 * FR-571: for every errorCode in `errorMessages`, the "What you can do" line a `FailureCallout` shows under the code's
 * copy. Import from `@/lib/errors`, never from here. Each line names only actions that exist in the app (or outside it,
 * such as on the Git host); `satisfies Record<ErrorCode, string>` and the FR-571 unit test keep it complete.
 */
import { ApiError, isErrorCode } from "./api-error";
import type { ErrorCode } from "./codes";

export const errorNextSteps = {
  // Common
  VALIDATION: "Correct the highlighted fields, then try again.",
  UNAUTHENTICATED: "Sign in again, then repeat what you were doing.",
  FORBIDDEN: "Ask a project Owner or an admin for the access you need.",
  NOT_FOUND: "Check the link, or go back and pick the item again. If it should be there, ask an Owner for access.",
  CONFLICT: "Reload the page to see the latest version, then make your change again.",
  ANTIFORGERY: "Reload the page, then try again.",
  // Accounts and members
  EMAIL_TAKEN: "Sign in with that email, or use another one.",
  AVATAR_INVALID: "Save the picture as a still JPEG, PNG or WebP under 2 MB, then upload it again.",
  INVALID_CREDENTIALS: "Check the email and password, or reset the password from the sign-in page.",
  GITHUB_AUTH_FAILED: "Try signing in with GitHub again, or sign in with your email and password.",
  SIGN_IN_FAILED: "Go back to the sign-in page and try again.",
  USER_NOT_FOUND: "Check the email, or invite the person to Tevrin first.",
  LAST_OWNER: "Make another member an Owner, then change this member.",
  // Lifecycle, gates, artifacts
  PHASE_PRECONDITION_FAILED: "Finish what the current phase still needs (its gates and artifacts), then move on.",
  GATE_PENDING: "Decide the waiting gate first, from the project or the gate inbox.",
  BUDGET_EXCEEDED: "Ask an Owner to raise the token budget in Settings.",
  WRONG_PHASE: "Open the project's current phase and continue from there.",
  ARTIFACT_NOT_DRAFT: "Reload the page to see the artifact's current version.",
  ARTIFACT_LOCKED: "Create a new version with Edit instead.",
  GATE_NOT_PENDING: "Reload the page to see who decided the gate.",
  INVALID_DECISION: "Pick one of the choices the gate offers.",
  DEFINITION_UNAVAILABLE: "Ask an admin to check which pipeline definitions this deployment can run.",
  REFINEMENT_IN_PROGRESS: "Wait for the refinement round to finish, then answer its questions.",
  // Review, release, rollback
  REVIEW_IN_PROGRESS: "Wait for the running review to finish; its report shows on the Review page.",
  NOT_RELEASING: "Open the project's Release page to see where it is.",
  RELEASE_IN_PROGRESS: "Wait for the running release; the page shows its outcome.",
  MERGE_CONFLICT: "Resolve the conflict on the project branch, then retry the release.",
  INVALID_TARGET_VERSION: "Pick a recorded checkpoint below the current one.",
  ROLLBACK_BLOCKED: "Wait for the running step or agent run to finish, or pause execution, then try again.",
  RATE_LIMITED: "Wait a moment, then try again.",
  TAG_EXISTS: "Start the version with a number that isn't tagged yet, or remove the tag on the Git host.",
  VERSION_INVALID: "Enter the version as MAJOR.MINOR.PATCH, for example 1.2.0.",
  VERSION_NOT_GREATER: "Enter a version above the latest released one.",
  VERSION_IN_PROGRESS: "Release the version in development first.",
  RELEASE_NOT_MERGED: "Merge the release's pull request on the Git host first.",
  NOT_RELEASED: "Release the current version first.",
  // External services
  UPSTREAM_ERROR: "Try again in a moment. If it keeps failing, check the service's status page.",
  CREDENTIAL_INVALID: "Copy the whole key again from the provider and save it under Connections.",
  CREDENTIAL_NOT_OWNER: "Add your own key under Connections, then bind it.",
  GITHUB_NOT_CONNECTED: "Connect GitHub under Connections → GitHub.",
  GITHUB_APP_NOT_INSTALLED: "Install the Tevrin GitHub App on the account or repository, then try again.",
  REPO_NAME_TAKEN: "Choose another repository name.",
  GITHUB_RATE_LIMITED: "Wait for GitHub's limit to reset, then try again.",
  GIT_ERROR: "Check the repository and your access on the Git host, then try again.",
  // Deployment platforms
  PLATFORM_GIT_NOT_CONNECTED: "Connect the repository in the platform's settings, then verify again.",
  PLATFORM_PLAN_LIMIT: "Upgrade the platform plan, or choose a setup the plan allows.",
  PLATFORM_ERROR: "Try again later, or check the deployment log on the platform.",
  DEPLOYMENT_GROUP_INVALID: "Put these parts in separate projects, or change the group.",
  PLATFORM_RESOURCE_EXISTS: "Link the existing project, or choose another name.",
  PLATFORM_RATE_LIMITED: "Nothing to do: Tevrin retries the deployment.",
  DEPLOYMENT_ACTION_UNSUPPORTED: "Do this on the platform itself.",
  DEPLOYMENT_NOT_CONFIGURED: "Ask an Owner to set up targets in Settings → Deployment.",
  INVALID_DEPLOYMENT: "Pick a ready production deployment to roll back to.",
  DEPLOYMENT_TIMEOUT: "Check the deployment on the platform, then deploy again.",
  // Import an existing repository
  TAG_NOT_FOUND: "Pick another released version, or choose Never released.",
  RELEASE_CANCELLED: "Start the release again when you're ready.",
  PR_CLOSED: "Reopen the pull request on the Git host, then retry the release.",
  MERGE_TIMEOUT: "Merge the pull request, or fix what blocks it, then retry the release.",
  // One-use links
  LINK_EXPIRED: "Ask for a new link.",
  LINK_USED: "Open the item in Tevrin instead, or ask for a new link.",
  // Engine run control and triggers
  RUN_CONTROLLED_BY_HOST: "Start or control this run from the pages that own it.",
  RUN_ALREADY_ACTIVE: "Open the run in progress, or wait for it to finish before starting another.",
  RUN_NOT_ACTIVE: "Start a new run with Start run.",
  INPUT_INVALID: "Correct the highlighted input fields, then submit again.",
  SOURCE_ARTIFACT_MISSING: "Lock a version of that artifact on the Project artifacts page, then start the run.",
  SCHEDULE_INVALID: "Check the cron expression and the timezone.",
  TRIGGER_NOT_SUPPORTED: "Start the pipeline another way, such as Start run.",
  OUTCOME_TARGET_MISSING: "Record the outcome on a run that reached its target stage.",
  PROJECT_KIND_MISMATCH: "Run this pipeline in a project of its kind.",
  // User packs
  LIMIT_EXCEEDED: "Remove something from the pack first.",
  PACK_SLUG_TAKEN: "Choose another name.",
  PACK_INVALID: "Open the pack's problems list and fix each one.",
  PACK_VERSION_UNAVAILABLE: "Pick another version of the pack.",
  PACK_NOT_PUBLISHABLE: "Keep using the copy in this project. To publish a pack, start one of your own.",
  IMPORT_INVALID: "Fix the problems listed for the file, then import it again.",
  // Tools
  TOOL_CALL_BLOCKED: "Edit the tool so it calls an allowed address, then retry.",
  TOOL_RESPONSE_TOO_LARGE: "Edit the tool to ask for less data, then retry.",
  SECRET_REQUIRED: "Add the credentials under Apps → Access, then try again.",
  // Apps and access
  IDEMPOTENCY_CONFLICT: "Send the request with a new idempotency key.",
  QUOTA_EXCEEDED: "Wait for a run to finish or the daily limit to reset, then try again.",
  APP_DISABLED: "Ask the app's owner or an admin to enable it.",
  PACK_NOT_LISTED: "Choose another workflow in the marketplace.",
  ACCESS_BLOCKED: "Contact the workflow's publisher.",
  ACCESS_REVOKED: "Request access to the workflow again from its marketplace page.",
  INSUFFICIENT_SCOPE: "Request a token that includes the workflow's scope.",
  WEBHOOK_SIGNATURE_INVALID: "Sign the request with the webhook's current secret and a fresh timestamp.",
  WEBHOOK_REPLAY: "Nothing to do: the delivery was already received.",
  // Stage and run failures
  FANOUT_ISOLATION_BROKEN: "Check the stage's context providers in the pack, then start a new run.",
  VARIANT_CHOICE_INVALID: "Pick one of the variants the gate lists.",
  VALIDATOR_INVALID_OUTPUT: "Check the validator agent's prompt and model, then start a new run.",
  MAP_TOO_MANY_ITEMS: "Raise the stage's max_items limit or split the input, then start a new run.",
  TOOL_STATE_TOO_LARGE: "Shorten the stage's inputs or split the stage, then start a new run.",
  EXTERNAL_ACTION_REJECTED: "Approve the action next time if it should be sent, or start a new run.",
  FORMULA_EVAL: "Open the rule on the Rules page and check it with its examples.",
  FORMULA_LIMIT: "Simplify the rule or its inputs on the Rules page.",
  RENDER_FAILED: "Open the template rule on the Rules page and check its preview with the example inputs.",
  FETCH_NOT_FOUND: "Check the values the data source was given, then start a new run.",
  FETCH_UNAVAILABLE: "Start a new run once the data source is reachable.",
  MARKET_DATA_UNAVAILABLE: "Check the market data settings, then start a new run.",
  MARKET_DATA_NOT_FOUND: "Check the market or symbol in the run's inputs, then start a new run.",
  // Agent runs
  MISSING_INPUT: "Make sure the stage's inputs exist, then run it again.",
  INVALID_PLAN: "Run the agent again, or edit the plan yourself.",
  MISSING_SECTIONS: "Run the agent again, or add the missing sections yourself.",
  INVALID_OUTPUT: "Run the agent again. If it keeps failing, try another model.",
  MISSING_REQUIREMENT_IDS: "Run the agent again, or add the IDs and acceptance criteria yourself.",
  INVALID_REQUIREMENT_TAGS: "Run the agent again, or fix the tags yourself.",
  UNCOVERED_REQUIREMENTS: "Add plan steps for them, or approve the plan as it is.",
  AGENT_SCOPE: "Move the files to the right steps, or approve the plan as it is.",
  PLAN_ORDER: "Reorder the steps, or approve the plan as it is.",
  PLAN_ONE_STEP_AT_A_TIME: "Run the agent again for a plan that says, or approve the plan as it is.",
  MISSING_VERCEL_CONFIG: "Add vercel.json to a step, or approve the plan as it is.",
  TOOL_LIMIT: "Nothing to do; if the answer is incomplete, run the agent again.",
  PROVIDER_NOT_CONFIGURED:
    "Ask an Owner to bind a connection for each provider in Settings → LLM, or set those agents to Use project default.",
  MODEL_UNAVAILABLE: "Choose another model for the agents named, in Settings → LLM or the pack's agent editor.",
  PROVIDER_ERROR: "Run it again in a moment, or choose another model.",
  LLM_PROVIDER_UNAVAILABLE: "Choose another provider, or add a connection under Connections.",
  // Restore and stack
  RESTORE_NOT_ALLOWED: "Check why under the version, or edit the latest version instead.",
  STACK_INCOMPATIBLE: "Change the choices listed so they work together.",
  STACK_LOCKED: "Start a new version to change the stack.",
  VCS_MISMATCH: "Choose the version control that matches the repository's host.",
  STACK_CHANGE_UNPLANNED: "Add a plan step for the stack change.",
  UNDECLARED_GENERATED_FILE: "Declare the file in the step that generates it.",
  // Git hosts
  GIT_NOT_CONNECTED: "Connect your Git host under Connections, or ask an Owner to re-bind the project.",
  GIT_HOST_NOT_ALLOWED: "Use a public GitLab address.",
  GIT_AUTH_FAILED: "Try signing in with your Git host again.",
  CONNECTION_SCOPE_INSUFFICIENT: "Create a token with the permissions listed, then save it again.",
  UPSTREAM_RATE_LIMITED: "Wait a few minutes, then try again.",
  GITLAB_RATE_LIMITED: "Nothing to do: Tevrin retries after the limit resets.",
  BITBUCKET_RATE_LIMITED: "Nothing to do: Tevrin retries after the limit resets.",
  PLATFORM_PERMISSION_MISSING: "Update the GitHub App's permissions and accept them on each installation.",
  // Databases
  PREVIEW_DATABASE_DIVERGED: "Reset the preview database from the Deployments page.",
  INVALID_STATE: "Wait for the running work to finish, then try again.",
  MIGRATION_FAILED: "Fix the migration in the repository, then run it again.",
  MIGRATION_HISTORY_DIVERGED: "Bring the database's migration history in line with the repository, then run again.",
  DATABASE_PROVISIONING_FAILED: "Check the platform account, then create the database again.",
  DATABASE_PROVISIONING_TIMEOUT: "Check the database on the platform, then try again.",
  // Issue trackers
  TRACKER_SITE_NOT_ALLOWED: "Enter only the site name, such as acme.atlassian.net, without a path.",
  TRACKER_NOT_CONNECTED: "Connect the tracker under Connections.",
  TRACKER_PERMISSION_MISSING: "Update the GitHub App to include the Issues permission.",
  TRACKER_QUERY_INVALID: "Fix the query, then search again.",
  TRACKER_RATE_LIMITED: "Nothing to do: Tevrin retries after the limit resets.",
  TRACKER_IMPORT_FAILED: "Try the import again, or import fewer items.",
  SOURCE_ITEMS_TOO_LARGE: "Remove some items, or choose a larger model.",
  UNCOVERED_SOURCE_ITEMS: "Cite them in a requirement, or approve the specification as it is.",
  // Stack inference
  STACK_INFER_NO_CODE: "Choose the stack yourself.",
  STACK_PROFILE_INVALID: "Run the agent again on the Analysis page, or fill in the profile yourself.",
  STACK_PROFILE_INCOMPLETE: "Answer the listed questions, then approve.",
} as const satisfies Record<ErrorCode, string>;

/** For an error that isn't an API error (the network, or the browser): the request didn't reach Tevrin. */
export const offlineNextStep = "Check your connection, then try again.";

/** FR-571: the "What you can do" line for an errorCode, or `null` for a code Tevrin doesn't know. */
export function nextStepForCode(code: string | null | undefined): string | null {
  return isErrorCode(code) ? errorNextSteps[code] : null;
}

/**
 * FR-571: the "What you can do" line for any thrown error: the code's line; for an API error without a known code (a
 * server error), trying again shortly; for anything else (the request didn't get an answer), checking the connection.
 */
export function nextStepFor(error: unknown): string {
  if (error instanceof ApiError) {
    return nextStepForCode(error.errorCode) ?? "Try again in a moment. If it keeps failing, tell your Tevrin admin.";
  }
  return offlineNextStep;
}
