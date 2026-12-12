import { hostRateLimited, type ErrorCode } from "./codes";

/**
 * FR-436: context-specific copy, part 2 (LLM and Git host bindings, repositories and the remaining actions). Merged
 * into `contextualErrorMessages` in ./contexts.ts.
 */
export const integrationContextMessages = {
  /** PATCH /api/projects/:id/settings/llm (FR-79). */
  llmBinding: {
    FORBIDDEN: "Only project Owners can change the LLM settings or the bound connection.",
    VALIDATION: "The connection must be for the chosen provider.",
  },
  /** POST /api/admin/integrations/github/manifest (FR-80). */
  githubAppRegistration: {
    CONFLICT: "A Tevrin GitHub App is already registered. The page now shows it.",
    GITHUB_AUTH_FAILED:
      "GitHub didn't finish registering the App (the registration may have expired or been cancelled). Nothing was saved; start again.",
    FORBIDDEN: "Only administrators can register the GitHub App, and only from a browser session.",
  },
  /** GET/DELETE /api/me/connections/github (FR-81). */
  githubConnection: {
    FORBIDDEN: "Your GitHub connection can only be changed from a signed-in browser session, not with an API token.",
  },
  /** GET /api/me/github/repos · /owners · /refs (FR-81, FR-86). */
  githubRepos: {
    UPSTREAM_ERROR: "We couldn't load your repositories from GitHub. Try again in a moment.",
  },
  /** POST /api/me/github/repos (FR-81). */
  createGitHubRepo: {
    FORBIDDEN:
      "The Tevrin GitHub App can't create repositories: it needs the Administration permission, or you may not create repositories for that owner.",
    GITHUB_APP_NOT_INSTALLED:
      "The Tevrin GitHub App isn't installed on that owner, so it can't create the repository there. Install it first.",
    UPSTREAM_ERROR: "GitHub couldn't create the repository right now. Nothing was created; try again in a moment.",
  },
  /** POST /api/projects/:id/settings/git/switch-to-app (FR-83). */
  switchGitToApp: {
    FORBIDDEN:
      "Only project Owners with write access to the repository on GitHub can switch it to the GitHub App.",
    GITHUB_NOT_CONNECTED:
      "Connect your GitHub account first (under Connections), so Tevrin can check your access to the repository.",
    GITHUB_APP_NOT_INSTALLED:
      "The Tevrin GitHub App can't access this repository. Install it on the repository, then try again.",
  },
  /** POST /api/projects (FR-86): a github_app repo needs push access for the caller; FR-73 import versions. */
  createProject: {
    FORBIDDEN: "You need write access to this repository on GitHub to create a build project on it. Pick another repository.",
    VERSION_INVALID:
      "Enter a version as MAJOR.MINOR.PATCH with an optional -prerelease, for example 1.2.0 or 2.0.0-beta.1.",
    VERSION_NOT_GREATER: "The version to develop must be greater than the currently released version.",
    TAG_EXISTS: "The repository already has a tag for this version. Choose a higher version to develop.",
    TAG_NOT_FOUND:
      "That tag isn't in the repository (it may have been deleted). Pick another released version, or choose Never released.",
    NOT_FOUND:
      "We couldn't find that repository, or the access token can't see it. Check the URL and the token's repository access.",
    CREDENTIAL_NOT_OWNER: "You can only use one of your own Vercel connections. Pick another, or skip deployment.",
    PLATFORM_GIT_NOT_CONNECTED: "{platform} can't see this repository. Connect it in {platform}, then try again.",
  },
  /** POST /api/projects `git` with `mode: gitlab` (FR-132, FR-136, FR-141): the bound connection and the picked project. */
  createProjectGitLab: {
    CREDENTIAL_NOT_OWNER:
      "You can only bind one of your own GitLab connections. Pick another, or connect GitLab under Connections.",
    GIT_NOT_CONNECTED:
      "This GitLab connection no longer works: GitLab rejected it, or an administrator disabled its instance. Reconnect it under Connections, or pick another.",
    FORBIDDEN:
      "Your GitLab account needs Developer access or higher on this project for Tevrin to work on it. Pick another project, or ask its maintainers for access.",
    NOT_FOUND:
      "That GitLab project or connection no longer exists, or your GitLab account can't see it. Pick another project.",
    UPSTREAM_ERROR: "We couldn't reach GitLab to check the project. Nothing was created; try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("GitLab", "Nothing was created"),
  },
  /** PATCH /api/projects/:id/settings/git `connectionId`: Rebind (FR-136). */
  gitBinding: {
    CREDENTIAL_NOT_OWNER: "You can only bind one of your own GitLab connections. Pick another.",
    GIT_NOT_CONNECTED:
      "That GitLab connection no longer works: GitLab rejected it, or an administrator disabled its instance. Reconnect it under Connections, then bind it.",
    FORBIDDEN:
      "Your GitLab account needs Developer access or higher on this repository to bind it. Ask a maintainer for access, or ask another Owner to re-bind.",
    NOT_FOUND: "That GitLab connection no longer exists. Pick another, or connect GitLab under Connections.",
    VALIDATION: "That connection is for a different GitLab instance than the project's repository. Pick another.",
    UPSTREAM_ERROR: "We couldn't reach GitLab to check your access. Nothing changed; try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("GitLab", "Nothing changed"),
  },
  /** POST /api/projects `git` with `mode: bitbucket` (FR-135, FR-136, FR-141): the bound connection and the picked repository. */
  createProjectBitbucket: {
    CREDENTIAL_NOT_OWNER:
      "You can only bind one of your own Bitbucket connections. Pick another, or connect Bitbucket under Connections.",
    GIT_NOT_CONNECTED:
      "This Bitbucket connection no longer works: Bitbucket rejected it, or it is missing scopes. Reconnect it under Connections, or pick another.",
    FORBIDDEN:
      "Your Bitbucket account needs write access to this repository for Tevrin to work on it. Pick another repository, or ask its admins for access.",
    NOT_FOUND:
      "That Bitbucket repository or connection no longer exists, or your Bitbucket account can't see it. Pick another repository.",
    UPSTREAM_ERROR: "We couldn't reach Bitbucket to check the repository. Nothing was created; try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("Bitbucket", "Nothing was created"),
  },
  /** PATCH /api/projects/:id/settings/git `connectionId` on a Bitbucket project: Rebind (FR-136). */
  gitBindingBitbucket: {
    CREDENTIAL_NOT_OWNER: "You can only bind one of your own Bitbucket connections. Pick another.",
    GIT_NOT_CONNECTED:
      "That Bitbucket connection no longer works: Bitbucket rejected it, or it is missing scopes. Reconnect it under Connections, then bind it.",
    FORBIDDEN:
      "Your Bitbucket account needs write access to this repository to bind it. Ask a workspace admin for access, or ask another Owner to re-bind.",
    NOT_FOUND: "That Bitbucket connection no longer exists. Pick another, or connect Bitbucket under Connections.",
    VALIDATION: "That connection can't be bound to this project. Pick another.",
    UPSTREAM_ERROR: "We couldn't reach Bitbucket to check your access. Nothing changed; try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("Bitbucket", "Nothing changed"),
  },
  /** POST /api/projects `llm` (FR-159): the AI model section's connection. */
  createProjectLlm: {
    CREDENTIAL_NOT_OWNER: "You can only use one of your own connections. Pick another, or add a key under Connections.",
    NOT_FOUND: "That connection no longer exists. Pick another, or add a key under Connections.",
    VALIDATION: "Enter the model id, and pick a connection for the chosen provider.",
  },
  /** POST /api/stack/detect (FR-118): detection never blocks, so the copy says what to do instead. */
  detectStack: {
    GIT_NOT_CONNECTED:
      "Connect your GitHub account under Connections to detect the stack, or choose each layer yourself.",
    NOT_FOUND: "We couldn't read that repository or ref, so nothing was detected. Choose each layer yourself.",
    VALIDATION: "We couldn't read that repository, so nothing was detected. Choose each layer yourself.",
    FORBIDDEN: "GitHub refused to list the repository's files, so nothing was detected. Choose each layer yourself.",
  },
  /** POST /api/stack/detect for a GitLab import (FR-141). */
  detectStackGitLab: {
    GIT_NOT_CONNECTED:
      "Your GitLab connection no longer works, so nothing was detected. Reconnect it under Connections, or choose each layer yourself.",
    NOT_FOUND: "We couldn't read that project or ref, so nothing was detected. Choose each layer yourself.",
    VALIDATION: "We couldn't read that project, so nothing was detected. Choose each layer yourself.",
    FORBIDDEN: "GitLab refused to list the project's files, so nothing was detected. Choose each layer yourself.",
  },
  /** POST /api/stack/detect for a Bitbucket import (FR-141). */
  detectStackBitbucket: {
    GIT_NOT_CONNECTED:
      "Your Bitbucket connection no longer works, so nothing was detected. Reconnect it under Connections, or choose each layer yourself.",
    NOT_FOUND: "We couldn't read that repository or ref, so nothing was detected. Choose each layer yourself.",
    VALIDATION: "We couldn't read that repository, so nothing was detected. Choose each layer yourself.",
    FORBIDDEN: "Bitbucket refused to list the repository's files, so nothing was detected. Choose each layer yourself.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("Bitbucket"),
  },
  /** PUT /api/projects/:id/stack and the start-version stack change (FR-117). */
  changeStack: {
    FORBIDDEN: "Only project Owners can change the stack.",
    CONFLICT: "Someone else changed the project at the same time. Reload to see the latest, then try again.",
    STACK_LOCKED:
      "The stack can't change after the implementation plan is locked. Start a new version to change it.",
  },
  /** POST/PATCH /api/admin/integrations/gitlab[/:id] · /:id/check (FR-130). */
  gitlabInstance: {
    CONFLICT:
      "A GitLab instance with this base URL already exists, or this instance can't change that way: gitlab.com keeps its address, an instance in use keeps its base URL, and an instance configured in the server's environment only changes Enabled here.",
    UPSTREAM_ERROR:
      "Tevrin couldn't reach a GitLab at that address (GET /api/v4/version didn't answer like GitLab). Check the base URL and try again.",
    NOT_FOUND: "That GitLab instance no longer exists. The list now shows the latest.",
    FORBIDDEN: "Only administrators can change GitLab instances, and only from a browser session.",
  },
  /** DELETE /api/admin/integrations/gitlab/:id (FR-130). */
  deleteGitLabInstance: {
    CONFLICT:
      "This GitLab instance can't be removed: projects use it, or it is gitlab.com or configured in the server's environment. Disable it instead.",
    NOT_FOUND: "That GitLab instance was already removed. The list now shows the latest.",
    FORBIDDEN: "Only administrators can remove GitLab instances, and only from a browser session.",
  },
  /** POST/DELETE /api/me/connections/gitlab · /:id/test (FR-131). */
  gitlabConnection: {
    CREDENTIAL_INVALID:
      "GitLab rejected this token, so it wasn't saved. Check that you copied the whole token and that it hasn't expired or been revoked.",
    NOT_FOUND: "That GitLab instance or connection no longer exists. The page now shows the latest.",
    UPSTREAM_ERROR: "We couldn't reach GitLab to check the token. Nothing changed; try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("GitLab"),
    FORBIDDEN: "Connections can only be changed from a signed-in browser session, not with an API token.",
  },
  /** GET/POST /api/auth/gitlab/link: confirm linking a GitLab sign-in to the account with its email (FR-131). */
  gitlabLink: {
    FORBIDDEN:
      "You're signed in to a different Tevrin account. Sign out, then sign in to the account with this GitLab email to link it.",
    NOT_FOUND: "This GitLab sign-in is no longer waiting to be linked (links last 10 minutes). Continue with GitLab again.",
    CONFLICT: "This GitLab account is already linked to another Tevrin account.",
  },
  /** GET /api/me/git/gitlab/repos · /owners (FR-132). */
  gitlabRepos: {
    UPSTREAM_ERROR: "We couldn't load your projects from GitLab. Try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("GitLab"),
    GIT_NOT_CONNECTED:
      "This GitLab connection no longer works: GitLab rejected it, or an administrator disabled its instance. Reconnect it under Connections.",
    NOT_FOUND: "That GitLab connection no longer exists. Pick another, or connect GitLab under Connections.",
  },
  /** POST /api/me/git/gitlab/repos (FR-132). */
  createGitLabRepo: {
    REPO_NAME_TAKEN: "A project with this name or path already exists in that namespace. Choose another name or path.",
    FORBIDDEN: "GitLab doesn't let you create projects there. Pick your personal namespace or another group.",
    UPSTREAM_RATE_LIMITED:
      "GitLab's project-creation limit was reached, so nothing was created. Try again later.",
    UPSTREAM_ERROR: "GitLab couldn't create the project right now. Nothing was created; try again in a moment.",
    GIT_NOT_CONNECTED:
      "This GitLab connection no longer works: GitLab rejected it, or an administrator disabled its instance. Reconnect it under Connections.",
    NOT_FOUND: "That GitLab connection or group no longer exists. Pick another namespace.",
  },
  /** PUT/DELETE /api/admin/integrations/bitbucket (FR-133). */
  bitbucketConsumer: {
    CONFLICT:
      "The Bitbucket consumer is set in the server's configuration (Bitbucket__OAuth__*), so it can't be changed or removed here. Change it there and restart Tevrin.",
    FORBIDDEN: "Only administrators can change the Bitbucket consumer, and only from a browser session.",
  },
  /** POST/DELETE /api/me/connections/bitbucket · /:id/test (FR-134). */
  bitbucketConnection: {
    CREDENTIAL_INVALID:
      "Bitbucket rejected this email and token, so nothing was saved. Check the email of your Atlassian account, that you copied the whole token, and that it hasn't expired or been revoked. App passwords don't work.",
    NOT_FOUND: "That Bitbucket connection no longer exists. The page now shows the latest.",
    CONFLICT: "Bitbucket was connected at the same time elsewhere. Reload the page, then try again.",
    UPSTREAM_ERROR: "We couldn't reach Bitbucket to check the token. Nothing changed; try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("Bitbucket"),
    FORBIDDEN: "Connections can only be changed from a signed-in browser session, not with an API token.",
  },
  /** GET/POST /api/auth/bitbucket/link: confirm linking a Bitbucket sign-in to the account with its email (FR-134). */
  bitbucketLink: {
    FORBIDDEN:
      "You're signed in to a different Tevrin account. Sign out, then sign in to the account with this Bitbucket email to link it.",
    NOT_FOUND:
      "This Bitbucket sign-in is no longer waiting to be linked (links last 10 minutes). Continue with Bitbucket again.",
    CONFLICT: "This Bitbucket account is already linked to another Tevrin account.",
  },
  /** GET /api/me/git/bitbucket/repos · /owners (FR-135). */
  bitbucketRepos: {
    UPSTREAM_ERROR: "We couldn't load your repositories from Bitbucket. Try again in a moment.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("Bitbucket"),
    GIT_NOT_CONNECTED: "This Bitbucket connection no longer works: Bitbucket rejected it. Reconnect it under Connections.",
    NOT_FOUND: "That Bitbucket connection no longer exists. Pick another, or connect Bitbucket under Connections.",
  },
  /** POST /api/me/git/bitbucket/repos (FR-135). */
  createBitbucketRepo: {
    REPO_NAME_TAKEN: "A repository with this name already exists in that workspace. Choose another name.",
    FORBIDDEN: "Bitbucket doesn't let you create repositories there. Pick another workspace or project.",
    UPSTREAM_RATE_LIMITED: hostRateLimited("Bitbucket", "Nothing was created"),
    UPSTREAM_ERROR:
      "Bitbucket couldn't create the repository, or Tevrin couldn't push its first commit (the README on main). Check the workspace on Bitbucket: if the repository exists but is empty, delete it there, then try again.",
    GIT_NOT_CONNECTED: "This Bitbucket connection no longer works: Bitbucket rejected it. Reconnect it under Connections.",
    NOT_FOUND: "That Bitbucket connection, workspace or project no longer exists. Pick another.",
  },
  /** PATCH /api/admin/users/:id/role (FR-3). */
  changeSystemRole: {
    CONFLICT:
      "Tevrin needs at least one Admin, so the last Admin can't become a User. Make someone else an Admin first.",
    NOT_FOUND: "That user no longer exists. The list now shows the latest.",
    FORBIDDEN: "Only administrators can change system roles, and only from a browser session.",
  },
  /** POST /api/projects/:id/pipeline-runs from the Pipeline tab's Start run dialog (0.8.0 FR-362). */
  startPipelineRun: {
    FORBIDDEN: "Only project Contributors and Owners can start runs.",
    NOT_FOUND: "That pipeline isn't available any more. Pick another one.",
    INPUT_INVALID: "Some inputs don't match their schema. Fix them and try again.",
    VALIDATION: "One of the inputs isn't declared by this pipeline. Reload and try again.",
  },
  /** POST /api/pipeline-runs/:runId/inputs/:artifactKey from the Submit input dialog (0.8.0 FR-362). */
  submitPipelineInput: {
    FORBIDDEN: "Only project Contributors and Owners can submit input.",
    NOT_FOUND: "This run no longer takes that input. Reload to see the run.",
    INPUT_INVALID: "The input doesn't match its schema. Fix it and try again.",
    RUN_NOT_ACTIVE: "This run isn't waiting for input any more. The page now shows its latest state.",
  },
  /** POST /api/projects/:id/pipelines/:pipelineId/artifacts/:key/versions from Project artifacts (0.9.0 FR-372). */
  addProjectArtifactVersion: {
    FORBIDDEN: "Only project Contributors and Owners can add versions.",
    NOT_FOUND: "This pipeline no longer declares that artifact. Reload to see the latest.",
    INPUT_INVALID: "The content doesn't match the artifact's schema. Fix it and try again.",
    VALIDATION: "Add the content before saving the version.",
  },
  /** POST …/artifacts/:key/versions/:version/lock from Project artifacts (0.9.0 FR-372, D-0.8.0-19). */
  lockProjectArtifactVersion: {
    FORBIDDEN: "Only project Owners can lock versions.",
    NOT_FOUND: "That version no longer exists. The list now shows the latest.",
    ARTIFACT_NOT_DRAFT:
      "This version isn't a draft any more: it was locked, or a newer version superseded it. The list now shows the latest.",
    CONFLICT:
      "A newer version is already locked, or someone changed this at the same time. The list now shows the latest; add a new version to change it.",
  },
  /** POST /api/pipeline-runs/:runId/outcomes (declared form) from the run's Outcomes panel (0.9.0 FR-375). */
  recordOutcome: {
    FORBIDDEN: "Only project Contributors and Owners can record outcomes.",
    NOT_FOUND: "This run is no longer available. Reload to see the latest.",
    VALIDATION: "That value isn't valid for this outcome. Check it and try again.",
    CONFLICT: "Someone recorded this outcome at the same time. The panel now shows the latest; change it again if you need to.",
  },
  /** The Pipeline tab's Feedback section: add and delete agent feedback (0.8.0 FR-365). */
  agentFeedback: {
    FORBIDDEN: "You can delete only your own feedback, unless you're a project Owner.",
    NOT_FOUND: "That feedback entry was already deleted. The list now shows the latest.",
    VALIDATION: "Feedback must be 1 to 2,000 characters.",
  },
  /** The Pipeline tab's Triggers section: schedules and webhooks (0.8.0 FR-366). */
  pipelineTriggers: {
    FORBIDDEN: "Only project Owners can manage triggers.",
    NOT_FOUND: "That schedule or webhook was already deleted. The list now shows the latest.",
    TRIGGER_NOT_SUPPORTED: "This pipeline doesn't declare that trigger.",
    CONFLICT: "This webhook's secret was just rotated elsewhere. Reload to see the webhook, then rotate again if you need to.",
  },
  /** POST /api/pipeline-runs/:runId/gates/:gateId/approve|reject from the gate inbox (0.7.0 FR-307). */
  pipelineGateDecision: {
    FORBIDDEN: "Only project Owners can decide this gate.",
    GATE_NOT_PENDING: "This gate was already decided or cancelled, so nothing changed. The list now shows the gates still waiting.",
    NOT_FOUND: "This gate's project or run is no longer available to you. The list now shows the gates still waiting.",
  },
} as const satisfies Record<string, Partial<Record<ErrorCode, string>>>;
