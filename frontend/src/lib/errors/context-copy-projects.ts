import type { ErrorCode } from "./codes";

/**
 * FR-436: context-specific copy, part 1 (projects, artifacts, execution, review, release, connections and
 * deployments). Merged into `contextualErrorMessages` in ./contexts.ts.
 */
export const projectContextMessages = {
  /** POST /api/apps — 409 CONFLICT means the user already has an app with that name (FR-472). */
  createApp: {
    CONFLICT: "You already have an app with this name. Choose another name.",
  },
  /** POST /api/projects/:id/members — 409 CONFLICT means the user is already a member (FR-8). */
  addMember: {
    CONFLICT: "That user is already a member of this project.",
  },
  /** POST /api/projects/:id/artifacts/:type — a new draft from edited Markdown (FR-18). */
  createArtifactDraft: {
    WRONG_PHASE:
      "This artifact can't be edited in the project's current phase.",
    /** `baseVersion` is no longer the latest version; `errorMessage` names it when the details carry `latestVersion: N`. */
    CONFLICT:
      "Someone saved a newer version while you were editing. Your text is kept here: copy it, then cancel and edit again to start from their version.",
    /** FR-18, FR-29: an edited plan's plan block breaks the plan rules; the reasons are in `details`. */
    INVALID_PLAN:
      "The plan in the plan block is invalid, so it wasn't saved. Fix these problems and save again.",
  },
  /** POST /api/projects/:id/artifacts/:type/versions/:v/restore (FR-58); RESTORE_NOT_ALLOWED uses its `reason`. */
  restoreArtifact: {
    VALIDATION: "This is already the latest version, so there is nothing to restore.",
    CONFLICT:
      "Someone saved a newer version at the same time. The page now shows the latest versions; try again if you still need this one.",
    FORBIDDEN: "Only Contributors and Owners can restore a version.",
  },
  /** POST /api/projects/:id/refinement/run (FR-27). */
  startRefinement: {
    WRONG_PHASE:
      "Refinement rounds run only while the project is in the Refinement phase.",
    CONFLICT:
      "Someone else started a round at the same time. The page now shows it.",
  },
  /** GET /api/projects/:id/artifacts/:type/diff — the page only sends valid version pairs, so 400 means too large (FR-21). */
  artifactDiff: {
    VALIDATION:
      "These versions are too large to compare here: together they have more than 100,000 lines.",
  },
  /** POST /api/projects/:id/analysis/run (FR-180 Retry). INVALID_STATE adds the server's reason (errorMessage). */
  runStackAnalysis: {
    WRONG_PHASE: "The Stack Analyst runs only while the project is in the Analysis phase of a version that infers its stack.",
    CONFLICT: "Someone else started the Stack Analyst at the same time. The page now shows it.",
  },
  /** The same route asking the Stack Advisor again (FR-645, Owners). */
  runStackAdvisor: {
    WRONG_PHASE: "You can ask for a recommendation only while the project is in the Analysis phase.",
    CONFLICT: "Someone else asked at the same time. The page now shows it.",
    FORBIDDEN: "Only build project Owners can ask for a recommendation.",
  },
  /** POST /api/projects/:id/artifacts/:artifactId/approve · /reject of a stack_profile (FR-181, FR-183). */
  decideStackProfile: {
    WRONG_PHASE: "The stack profile is decided only while the project is in the Analysis phase.",
    ARTIFACT_NOT_DRAFT:
      "This profile can no longer be decided: it was already decided or replaced by a newer draft. The page now shows the latest state.",
    VALIDATION: "This profile can't be read, so it can't be approved. Edit it, or run the analysis again.",
  },
  /** POST /api/projects/:id/artifacts/:artifactId/approve · /reject (FR-17). */
  decideArtifact: {
    /** Also a stale draft: one created at an older project version (e.g. before a rollback or a newer approval). */
    ARTIFACT_NOT_DRAFT:
      "This draft can no longer be decided: it was already decided, replaced by a newer draft, or is out of date because the project moved on since it was created. The page now shows the latest state; edit the current version to make a new draft.",
    ARTIFACT_LOCKED:
      "This version is already approved and locked, so it can no longer be rejected.",
    WRONG_PHASE:
      "Artifacts of this type can't be decided in the project's current phase.",
    /** FR-30: the plan's plan block can't produce execution steps; the reasons are in `details`. */
    INVALID_PLAN:
      "This plan's plan block is invalid, so it can't be approved. Edit it as a new draft and fix these problems.",
  },
  /** POST /api/projects/:id/execution/start · /pause · /resume (FR-31, FR-37); the unmet conditions are in `details`. */
  /** POST /api/pipeline-runs/:runId/gates/:gateId/approve (FR-611) on a Build step_blocked escalation (FR-33): accept is refused there. */
  stepEscalationDecision: {
    INVALID_DECISION:
      "That decision isn't available for a blocked step. Choose Continue to retry the step, or Roll back to a checkpoint below the current one.",
  },
  executionControl: {
    PHASE_PRECONDITION_FAILED:
      "Execution can't be started or changed right now.",
    BUDGET_EXCEEDED:
      "This project has used its token budget, so no new step can start. An Owner can raise it in Settings.",
    CONFLICT:
      "Someone else changed execution at the same time. The page now shows the latest state.",
    FORBIDDEN:
      "Only Contributors and Owners can start, pause or resume execution.",
  },
  /** POST /api/projects/:id/review — run a review cycle now (FR-38). */
  startReview: {
    WRONG_PHASE:
      "A review can run only while the project is in the Review phase. The page now shows the latest state.",
    REVIEW_IN_PROGRESS:
      "A review is already queued or running. The page shows its result when it finishes.",
    CONFLICT:
      "Someone else changed the project at the same time. The page now shows the latest state; try again if a review is still needed.",
    FORBIDDEN: "Only Contributors and Owners can run a review.",
  },
  /** POST /api/projects/:id/git/pull-request — queue the pull request job again (FR-36). */
  retryPullRequest: {
    PHASE_PRECONDITION_FAILED:
      "The pull request can't be retried right now: the project must be in Execution with every step completed, or in Review, with no pull request recorded yet. The page now shows the latest state.",
    CONFLICT:
      "Opening the pull request is already queued or running. The page shows the outcome when it finishes.",
    FORBIDDEN:
      "Only Contributors and Owners can retry opening the pull request.",
  },
  /** POST /api/projects/:id/release — retry a failed release (FR-43). */
  retryRelease: {
    CONFLICT:
      "Someone else changed the project at the same time. The page now shows the latest state; retry if the release is still needed.",
    FORBIDDEN: "Only project Owners can retry a release.",
  },
  /** A failed release attempt's recorded `errorCode` (FR-42, FR-43), shown on Overview → Release. */
  releaseAttempt: {
    TAG_EXISTS:
      "The release tag already exists in the repository and points at a different commit, so it wasn't moved. Check the tag on the repository, then retry the release.",
    GIT_ERROR:
      "Git or GitHub refused the merge, tag or push. Check the repository access and the project branch, then retry the release.",
    RELEASE_CANCELLED:
      "A rollback cancelled this release before it ran. Retry the release once the project is ready again.",
  },
  /** PATCH /api/projects/:id/settings/git — the release settings: merge strategy and tag prefix (FR-64, FR-65, §4.10). */
  releaseSettings: {
    CONFLICT:
      "The tag prefix can't change while a release is in progress or awaiting its merge on the Git host. Try again once the release finishes.",
    FORBIDDEN: "Only project Owners can change the release settings.",
  },
  /** GET /api/projects/:id/releases/:releaseId/notes (FR-140, D-V4-7): Bitbucket's release notes. */
  releaseNotes: {
    NOT_FOUND: "These release notes are no longer available. The release tag on the Git host still holds them.",
    FORBIDDEN: "You don't have access to this project's release notes. Ask an Owner for access.",
  },
  /** GET /api/projects/:id/git/merge-readiness (FR-84). */
  mergeReadiness: {
    WRONG_PHASE: "Merge readiness is checked once the project reaches Review, and until it's released.",
  },
  /** POST /api/projects/:id/versions — Start new version (FR-60, FR-61). */
  startVersion: {
    VERSION_INVALID:
      "Enter a version as MAJOR.MINOR.PATCH with an optional -prerelease, for example 1.2.0 or 2.0.0-beta.1.",
    TAG_EXISTS:
      "A tag for this version already exists in the repository. Choose another version.",
    CONFLICT:
      "Someone else changed the project at the same time. Close this dialog to see the latest state, then try again.",
    FORBIDDEN: "Only project Owners can start a new version.",
    UPSTREAM_ERROR:
      "We couldn't check the repository's tags (GitHub failed or couldn't be reached). Try again in a moment.",
  },
  /** POST /api/projects/:id/rollback (FR-44, FR-45). */
  rollback: {
    CONFLICT:
      "Someone else changed the project at the same time. Close this dialog to see the latest state, then try again.",
    FORBIDDEN: "Only project Owners can roll back.",
    RATE_LIMITED:
      "A rollback ran less than a minute ago. Only one rollback per minute is allowed.",
  },
  /** GET/POST /api/approvals/:token — the one-click approval link confirmation page (FR-48). */
  approvalLink: {
    LINK_USED: "This approval link has already been used, so nothing changed.",
    LINK_EXPIRED:
      "This approval link has expired (links last 72 hours), so nothing changed. Open the project to decide the gate there.",
    FORBIDDEN:
      "Only Owners of this project can use this approval link. Sign in as an Owner, or ask one to decide the gate.",
    NOT_FOUND:
      "This approval link isn't valid. Check that you opened the whole link from the notification.",
    GATE_NOT_PENDING:
      "This gate was already decided or cancelled, so the link no longer does anything. Nothing changed.",
    CONFLICT:
      "Someone else changed the project at the same time. Reload the page and try again.",
  },
  /** PATCH /api/me/notifications/:id/read — the notification was deleted with its project. */
  markNotificationRead: {
    NOT_FOUND: "That notification no longer exists. The list now shows the latest.",
  },
  /** POST /api/admin/dead-letters/:jobId/retry (FR-51). */
  retryDeadLetter: {
    NOT_FOUND:
      "That job is no longer a dead letter: someone already retried it. The list now shows the latest.",
    CONFLICT:
      "The project already has an execution job queued or running. Retry this dead letter after it finishes.",
    FORBIDDEN: "Only administrators can retry dead letters, and only from a browser session.",
  },
  /** POST /api/me/connections/llm · /:id/test — the provider couldn't be reached (FR-78). */
  llmConnection: {
    UPSTREAM_ERROR: "We couldn't reach the provider to check the key. Nothing changed; try again in a moment.",
    FORBIDDEN: "Connections can only be changed from a signed-in browser session, not with an API token.",
    CREDENTIAL_INVALID:
      "The provider rejected this key, so it wasn't saved. Check that you copied the whole key and that it is active.",
  },
  /**
   * /api/me/connections/platforms[/:id] · /:id/test (FR-142). `{provider}` is completed by platformConnectionMessage().
   */
  platformConnection: {
    UPSTREAM_ERROR: "We couldn't reach {provider} to check the token. Nothing changed; try again in a moment.",
    UPSTREAM_RATE_LIMITED: "{provider} is rate limiting requests. Nothing changed; try again in a few minutes.",
    FORBIDDEN: "Connections can only be changed from a signed-in browser session, not with an API token.",
    NOT_FOUND: "That connection no longer exists. The list now shows the latest.",
    CREDENTIAL_INVALID:
      "{provider} rejected this token, so it wasn't saved. Check that you copied the whole token, that it hasn't expired or been revoked, and that it is the type of token described above.",
  },
  /** FR-165 Jira: the email and token are checked together. */
  jiraConnection: {
    CREDENTIAL_INVALID:
      "Jira rejected this email and token, so nothing was saved. Check the site and email, and that you copied the whole token.",
  },
  /** FR-166 Linear: a personal API key. */
  linearConnection: {
    CREDENTIAL_INVALID: "Linear rejected this key, so nothing was saved. Check that you copied the whole key and that it is active.",
  },
  /** GET /api/me/trackers/:provider/containers · POST …/search (FR-169). `{tracker}` is completed by trackerBrowseMessage(). */
  trackerBrowse: {
    CONNECTION_SCOPE_INSUFFICIENT: "The {tracker} token doesn't have read access to this.",
    CREDENTIAL_NOT_OWNER: "That connection belongs to someone else. Use one of your own.",
    NOT_FOUND: "{tracker} couldn't find that, or the connection can't see it.",
    UPSTREAM_RATE_LIMITED: "{tracker} is rate limiting requests. Try again in a few minutes.",
    UPSTREAM_ERROR: "{tracker} returned an error or couldn't be reached. Try again later.",
  },
  /** POST and DELETE /api/projects/:id/sources[/:importId[/reimport]] (FR-171, FR-173). */
  sourceImport: {
    WRONG_PHASE: "Tracker items can only change during Refinement. New work belongs in a new version, or after a rollback.",
    FORBIDDEN: "Only Contributors and Owners can change the source items.",
    CREDENTIAL_NOT_OWNER: "That connection belongs to someone else. Use one of your own.",
    NOT_FOUND: "That import or connection no longer exists. The list now shows the latest.",
    CONFLICT: "Someone else changed the source items at the same time. The list now shows the latest; try again.",
  },
  /** FR-142 Vercel: the 0.2.0 copy (FR-87), naming team tokens. */
  vercelConnection: {
    UPSTREAM_ERROR: "We couldn't reach Vercel to check the token. Nothing changed; try again in a moment.",
    FORBIDDEN: "Connections can only be changed from a signed-in browser session, not with an API token.",
    CREDENTIAL_INVALID:
      "Vercel rejected this token, so it wasn't saved. Check that you copied the whole token, that it hasn't expired and, for a team token, that it can access the team.",
  },
  /** FR-142 Cloudflare: an account-owned (cfat_) token is refused before calling Cloudflare. */
  cloudflareConnection: {
    CONNECTION_SCOPE_INSUFFICIENT:
      "This is a Cloudflare account-owned token (it starts with cfat_), so it wasn't saved. Workers Builds needs a user API token: create one under My Profile → API Tokens with Workers Scripts Edit, Workers CI Edit, Account Settings Read and User Details Read.",
  },
  /** FR-142 Railway: a workspace token also needs its workspace id. */
  railwayConnection: {
    CREDENTIAL_INVALID:
      "Railway rejected this token, so it wasn't saved. Check that you copied the whole token and, for a workspace token, that the Workspace ID is the token's workspace.",
  },
  /** PUT /api/projects/:id/settings/deployment/targets/:component (FR-144). */
  deploymentTarget: {
    FORBIDDEN: "Only project Owners can change the deployment targets.",
    CREDENTIAL_NOT_OWNER:
      "You can only bind one of your own connections. Pick one of yours, or add a token under Connections.",
    VALIDATION: "Check the target's settings: some fields need attention.",
    UPSTREAM_ERROR: "A service Tevrin needs for this failed or couldn't be reached, so nothing changed. Try again in a moment.",
    CONFLICT: "Someone else changed the deployment settings at the same time. The page now shows the latest; try again.",
  },
  /** PUT, DELETE and retry of /api/projects/:id/settings/deployment/groups/:provider (FR-190, FR-191). */
  deploymentGroup: {
    FORBIDDEN: "Only project Owners can change the deployment groups.",
    CREDENTIAL_NOT_OWNER:
      "You can only bind one of your own connections. Pick one of yours, or add a token under Connections.",
    VALIDATION: "Check the group's settings: some fields need attention.",
    NOT_FOUND: "That connection or group no longer exists. Refresh the page and try again.",
    CONFLICT: "The group changed or already has platform resources. The page now shows the latest; try again.",
  },
  /** PUT /api/projects/:id/settings/deployment/databases/:environment (FR-152). */
  databaseSetup: {
    FORBIDDEN: "Only project Owners can change the databases.",
    CREDENTIAL_NOT_OWNER:
      "You can only bind one of your own connections. Pick one of yours, or add a token under Connections.",
    VALIDATION: "Check the database settings: some fields need attention.",
    NOT_FOUND: "That connection no longer exists. Pick another one, or add a token under Connections.",
    UPSTREAM_ERROR: "The database platform failed or couldn't be reached, so nothing changed. Try again in a moment.",
    CONFLICT: "The database is busy or someone else changed it at the same time. The page now shows the latest; try again.",
  },
  /** DELETE /api/projects/:id/settings/deployment/databases/:environment (FR-152). */
  databaseUnlink: {
    FORBIDDEN: "Only project Owners can unlink a database.",
    CONFLICT: "The database is busy (it's being set up or migrated). Try again when it's done.",
  },
  /** POST /api/projects/:id/settings/deployment/databases/:environment/restore (FR-152, §4.21 Paused). */
  databaseRestore: {
    FORBIDDEN: "Only project Owners can restore a paused database.",
    DEPLOYMENT_ACTION_UNSUPPORTED: "{platform} can't restore this database, so nothing changed.",
    CONFLICT: "The database isn't paused any more, or another action is running. The page now shows the latest.",
    DEPLOYMENT_NOT_CONFIGURED: "This database isn't set up, so there's nothing to restore.",
    CREDENTIAL_INVALID:
      "The platform rejected the bound connection's token. Replace the token under Connections, then try again.",
    UPSTREAM_ERROR: "The database platform failed or couldn't be reached, so nothing was restored. Try again in a moment.",
  },
  /** POST /api/projects/:id/settings/deployment/databases/preview/reset (FR-148). */
  databaseReset: {
    FORBIDDEN: "Only project Owners can reset the preview database.",
    NOT_FOUND: "There's no preview database to reset. Set one up first.",
  },
  /** POST /api/projects/:id/settings/deployment/targets/:component/verify (FR-144). */
  deploymentVerify: {
    FORBIDDEN: "Only project Owners can check a deployment target.",
  },
  /** DELETE /api/projects/:id/settings/deployment/targets/:component (FR-144). */
  deploymentUnbind: {
    FORBIDDEN: "Only project Owners can unbind a deployment target.",
  },
  /** PUT /api/projects/:id/settings/deployment/env/:key (FR-145): 502 means saved in Tevrin but not pushed to a platform. */
  deploymentEnvSave: {
    FORBIDDEN: "Only project Owners can edit environment variables.",
    UPSTREAM_ERROR:
      "Saved in Tevrin, but pushing it to a deployment platform failed. Tevrin pushes it again on the next save or deployment.",
  },
  /** DELETE /api/projects/:id/settings/deployment/env/:key (FR-145): nothing is deleted when a platform can't delete it. */
  deploymentEnvDelete: {
    FORBIDDEN: "Only project Owners can delete environment variables.",
    UPSTREAM_ERROR: "A deployment platform couldn't delete it, so nothing was deleted. Try again in a moment.",
  },
  /** POST /api/projects/:id/deployments/preview · /:deploymentId/redeploy (FR-90, FR-91). */
  deploy: {
    FORBIDDEN: "Only Contributors and Owners can deploy a preview, and only Owners can redeploy production.",
    UPSTREAM_ERROR: "The deployment platform failed or couldn't be reached, so no deployment was created. Try again in a moment.",
  },
  /** POST /api/projects/:id/deployments/:deploymentId/rollback (FR-91, FR-150; `/promote` is its 0.2.0 alias). */
  rollbackDeployment: {
    FORBIDDEN: "Only project Owners can roll back a production deployment.",
    INVALID_DEPLOYMENT:
      "This deployment can't be rolled back to: only a ready production deployment that isn't live can. The list now shows the latest.",
    DEPLOYMENT_ACTION_UNSUPPORTED: "{platform} doesn't support rollback, so nothing changed.",
    UPSTREAM_ERROR: "The deployment platform failed or couldn't be reached, so nothing was rolled back. Try again in a moment.",
  },
} as const satisfies Record<string, Partial<Record<ErrorCode, string>>>;
