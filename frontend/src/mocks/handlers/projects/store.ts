import type { Schemas } from '../../../api/client'
import type { ProjectRole } from '../../../lib/permissions'
import { bitbucketDb, findBitbucketConnection } from '../bitbucket'
import { findGitLabConnection, gitlabDb } from '../gitlab'
import { problem } from '../problem'
import { validation } from './access'

/** FR-436: the project mocks' stored shapes, Git settings helpers and in-memory store. Import from ../projects, not from here. */

export type Project = Schemas['ProjectDto']
export type Summary = Schemas['ProjectSummaryDto']
export type State = Schemas['ProjectStateDto']
export type Member = Schemas['MemberDto']
export type GitSettings = Schemas['GitSettingsDto']
export type LlmSettings = Schemas['LlmSettingsDto']
type ProviderStatus = Schemas['LlmProviderStatusDto']
export type Channel = Schemas['NotificationChannelDto']
export type ReleaseVersion = Schemas['ReleaseVersionDto']

/**
 * A stored channel. `secret` is the webhook HMAC key, or for Slack/Teams the incoming-webhook URL (the API never
 * returns it: the DTO shows `hasSecret` and, for Slack/Teams, a masked target).
 */
/**
 * FR-612: a Build agent run as the mock stores it: the engine's agent run (without its run id, which comes from the
 * release version's run) and its detail fields.
 */
export type StoredAgentRun = Omit<Schemas['PipelineAgentRunDto'], 'runId'> & Omit<Schemas['PipelineAgentRunDetailDto'], 'run'>

export interface StoredChannel {
  id: string
  type: Channel['type']
  /** Email address or webhook URL; unused (empty) for Slack/Teams. */
  target: string
  secret: string | null
  events: Channel['events']
}

export interface StoredMember {
  userId: string
  role: ProjectRole
  createdAt: string
}

export interface StoredProject extends Omit<
    Project,
    | 'myRole'
    | 'releaseVersionId'
    | 'releasedVersion'
    | 'developmentVersion'
    | 'presetId'
    | 'presetName'
    | 'presetVersion'
    | 'deploymentsEnabled'
    | 'previewMigrationsEnabled'
    | 'movedTo'
  > {
  /** FR-447, §4.102: the engine projects this SDLC project's runs were moved into (default: none). */
  movedTo?: Project['movedTo']
  /** §4.21: a preview rollout has a migration step, even with no target. */
  previewMigrationsEnabled?: boolean
  members: StoredMember[]
  /**
   * FR-117 Settings → Stack: the composition pinned on the current release version (unset or null: none), and the seed
   * knobs for its lock and stack change; see mocks/handlers/stack.ts.
   */
  stack?: StoredStack
  /**
   * Release versions in any order (FR-62); the project's released, development and current versions are derived from
   * them (§4.10). Seeded with one version (0.1.0: in development, or released for a released project).
   */
  releaseVersions: ReleaseVersion[]
  /**
   * FR-70: the Repository Analyst's state per release version id (GET /refinement `codebaseSummary`); a version with a
   * `codebase_summary` artifact reads `completed`, one without an entry `not_needed`.
   */
  analyst?: Record<string, Schemas['CodebaseSummaryStatusDto']>
  /** Tags that already exist in the repository: starting a version whose tag is here answers TAG_EXISTS (FR-61). */
  repoTags?: string[]
  git: GitSettings
  /**
   * `canBind` is per caller (derived from the role); `binding` (the default provider's) is set by
   * mocks/handlers/connections.ts. FR-607: `agents` holds the agents' own choices and `otherBindings` the connection
   * bound for each other provider; `agentKeys` and `connections` are derived (mocks/handlers/project-llm.ts).
   */
  llm: Omit<LlmSettings, 'providers' | 'canBind' | 'agentKeys' | 'connections'> & {
    otherBindings?: Partial<Record<Schemas['LlmProvider'], Schemas['LlmBindingDto']>>
  }
  channels: StoredChannel[]
  /** `pendingGates` on /state is derived from `gates`. */
  state: Pick<State, 'artifacts' | 'execution' | 'review'>
  /** Gates, any status (FR-12–FR-15); see mocks/handlers/lifecycle.ts. */
  gates: Schemas['GateDto'][]
  /** Activity feed events in insertion order (FR-50). */
  events: Schemas['ActivityItemDto'][]
  /** Every artifact version, any type (FR-16); see mocks/handlers/artifacts.ts. */
  artifacts: Schemas['ArtifactDto'][]
  /** Agent runs, any order (the API lists newest first); see mocks/handlers/runs.ts (FR-23). */
  runs: StoredAgentRun[]
  /** Refinement rounds, oldest first, with the questions each completed round asked; see mocks/handlers/refinement.ts (FR-27). */
  refinementRounds: StoredRefinementRound[]
  /** Execution steps of approved plan versions (FR-30); see mocks/handlers/execution.ts. */
  executionSteps: StoredExecutionStep[]
  /** FR-57: attempt history per execution step id, oldest first; see mocks/handlers/execution.ts. */
  stepAttempts?: Record<string, Schemas['StepAttemptDto'][]>
  /** FR-57: the review cycle whose optimisation plan an artifact id is (review-fix runs). */
  planCycles?: Record<string, number>
  /** FR-57: why a plan's run is superseded, by plan artifact id (default copy when unset). */
  supersededReasons?: Record<string, string>
  /**
   * Set once execution was started or resumed (the mock's stand-in for the runner's queued work; FR-31). Left unset,
   * an in_progress or rejected step implies queued work; `false` means no job is queued (an interrupted runner).
   */
  executionStarted?: boolean
  /** The recorded pull request and its branch comparison (FR-36); unset or null until opened. See mocks/handlers/execution.ts. */
  pullRequest?: Schemas['PullRequestDto'] | null
  /** A pull request job is queued or running (FR-36): POST /git/pull-request sets it and refuses with 409 CONFLICT while set. */
  pullRequestJobQueued?: boolean
  /** Compliance reports, oldest first (FR-38, FR-41); see mocks/handlers/review.ts. */
  complianceReports?: StoredComplianceReport[]
  /** Phase recorded at each checkpoint of the current release version (rollback restores it, §4.8, §4.10). */
  phaseAtVersion: Record<number, Project['currentPhase']>
  /** Release attempts, oldest first (FR-42, FR-43); see mocks/handlers/release.ts. */
  releases?: Schemas['ReleaseDto'][]
  /** FR-140: Tevrin's release notes per release attempt id (GET …/releases/:releaseId/notes; missing = `null`). */
  releaseNotes?: Record<string, string | null>
  /** Recorded rollbacks, oldest first (FR-44); see mocks/handlers/release.ts. */
  rollbacks?: Schemas['RollbackDto'][]
  /** When the last rollback ran (epoch ms), for the one-per-minute limit (FR-45). */
  lastRollbackAt?: number
  /** A step or agent run is in progress: POST /rollback answers 409 ROLLBACK_BLOCKED (FR-45). */
  rollbackBlocked?: boolean
  /** FR-84: the last merge-readiness result (GET /git/merge-readiness); unset derives a mergeable one. */
  mergeReadiness?: Schemas['MergeReadinessDto']
  /** FR-84: what the next `refresh=true` check returns (then becomes `mergeReadiness`). */
  mergeReadinessOnRefresh?: Schemas['MergeReadinessDto']
  /** FR-88: Settings → Deployment as stored (unset: never configured); see mocks/handlers/deployments.ts. */
  deployment?: StoredDeploymentSettings
  /** FR-88: environment variables with their values (never returned); see mocks/handlers/deployments.ts. */
  deploymentEnv?: StoredEnvVar[]
  /** FR-90, FR-91: deployments, any order (the API lists newest first); see mocks/handlers/deployments.ts. */
  deployments?: Schemas['DeploymentDto'][]
  /** FR-153: Supabase BaaS migration runs, any order (the API lists newest first); see mocks/handlers/migrations.ts. */
  migrationRuns?: Schemas['MigrationRunDto'][]
  /** FR-259: build checks, any order (the API lists newest first); see mocks/handlers/execution.ts and fixtures/build-checks.ts. */
  buildChecks?: Schemas['BuildCheckDto'][]
}

export interface StoredStack {
  composition?: Schemas['StackCompositionDto'] | null
  catalogVersion?: string
  /** `null`: a composition written by the FR-129 preset migration, not re-pinned yet. */
  catalogHash?: string | null
  planLocked?: boolean
  baseHasCode?: boolean
  layersChanged?: string[]
  legacyPreset?: Schemas['LegacyPresetDto'] | null
}

/** §4.17 R5: the VCS option of the project's repository host (Local: none, any VCS). */
export function repoVcsOfProject(p: StoredProject): string | null {
  return repoVcsOfMode(p.git.mode)
}

/** §4.17 R5: the VCS option fixed by a repository host (Local: any). */
export function repoVcsOfMode(mode: Schemas['GitProvider'] | undefined): string | null {
  return !mode || mode === 'local' ? null : mode === 'gitlab' ? 'vcs-gitlab' : mode === 'bitbucket' ? 'vcs-bitbucket' : 'vcs-github'
}

/**
 * FR-144–FR-146: Settings → Deployment as stored. `canBind` on the targets is derived per request; the setup job of a
 * target advances one step per GET (see mocks/handlers/deployments.ts).
 */
export interface StoredDeploymentSettings {
  targets: Schemas['DeploymentTargetDto'][]
  databases: Schemas['DeploymentDatabaseDto'][]
  publicPrefix: string | null
  originModel: Schemas['DeploymentOriginModelDto']
  /** Pack-declared variables: listed as `required` rows while no user value exists. */
  required: Pick<Schemas['DeploymentEnvVarDto'], 'key' | 'appliesTo' | 'environments' | 'sensitive' | 'public' | 'description'>[]
  /** Tevrin-written rows (§4.22): read-only. */
  derived: Schemas['DeploymentEnvVarDto'][]
  fakeMode: boolean
  /** FR-187: what the composition groups, as cards; `id` null until a PUT. Unset: none. */
  groups?: Schemas['DeploymentGroupDto'][]
}

/** An env var with its plaintext value (the mock's stand-in for the encrypted column). */
export type StoredEnvVar = Schemas['DeploymentEnvVarDto'] & { value: string }

/** A refinement round as stored: the round DTO plus the questions its run asked (null until it succeeds). */
export type StoredRefinementRound = Schemas['RefinementRoundDto'] & {
  questions: Omit<Schemas['RefinementQuestionDto'], 'answer'>[] | null
}

/** An execution step and the plan version it belongs to (and its preset specialist, FR-57/FR-76). */
export type StoredExecutionStep = Schemas['ExecutionStepDto'] & {
  planArtifactId: string
  agentKey?: string | null
  /** FR-121, FR-129: the retired 0.2.0 preset agent the step was planned for (it ran as `agentKey`). */
  legacyAgentKey?: string | null
  /** FR-638: the run summary's usage and tool calls (ExecutionStepSummaryDto only). */
  usage?: Schemas['AgentRunUsageDto']
  toolCallCount?: number
}

/** A compliance report plus the 0.2.0 detail fields (FR-56) that the 0.1.0 DTO lacks. */
export type StoredComplianceReport = Schemas['ComplianceReportDto'] & {
  regressions?: Schemas['RegressionDto'][]
  externalChecks?: Schemas['ExternalChecksDto'] | null
}

/** A request the mock API received (for assertions such as "the token was sent but never shown"). */
export interface RecordedRequest {
  method: string
  path: string
  body: unknown
}

/** 0.2.0 default (FR-79): system keys aren't allowed, so keyed providers are configured only by a bound connection. */
const defaultProviders = (): ProviderStatus[] => [
  { provider: 'anthropic', configured: false, defaultModel: 'claude-opus-5-5' },
  { provider: 'openai', configured: false, defaultModel: 'gpt-6-astra' },
  { provider: 'gemini', configured: false, defaultModel: 'gemini-4-carbon' },
  { provider: 'xai', configured: false, defaultModel: 'grok-4.7' },
  { provider: 'mistral', configured: false, defaultModel: 'mistral-large-4-0' },
  { provider: 'openrouter', configured: false, defaultModel: '' },
  { provider: 'ollama', configured: true, defaultModel: 'qwen2.5-coder' },
  { provider: 'fake', configured: true, defaultModel: 'fake-1' },
]

/**
 * Git settings as stored (FR-82, FR-83): defaults to a PAT project on acme/inventory without a token. `mode` follows
 * `provider`; `canSwitchToApp` is derived per caller by `gitDto`.
 */
export function gitSettings(overrides: Partial<GitSettings> = {}): GitSettings {
  const provider = overrides.mode ?? overrides.provider ?? 'github_pat'
  const app = provider === 'github_app'
  const repoFullName = overrides.repoFullName ?? (app ? 'acme/inventory' : null)
  return {
    repoUrl:
      provider === 'local' || provider === 'gitlab' || provider === 'bitbucket'
        ? null
        : `https://github.com/${repoFullName ?? 'acme/inventory'}`,
    defaultBranch: 'main',
    branchName: null,
    hasToken: false,
    installationId: app ? 9001 : null,
    repoId: app ? 4242 : null,
    appInstalledOnRepo: null,
    canSwitchToApp: false,
    mergeStrategy: 'tevrin_merges',
    tagPrefix: 'v',
    commitCreditEnabled: true,
    ...overrides,
    repoFullName,
    provider,
    mode: provider,
  }
}

/**
 * GET/PATCH /settings/git body: "Switch to GitHub App" is offered to Owners of a PAT project the App can access;
 * Rebind (FR-136) to Owners of a GitLab or Bitbucket project.
 */
export function gitDto(project: StoredProject, isOwner: boolean): GitSettings {
  const g = project.git
  return {
    ...g,
    canSwitchToApp: isOwner && g.mode === 'github_pat' && g.appInstalledOnRepo === true,
    canRebind: isOwner && (g.mode === 'gitlab' || g.mode === 'bitbucket'),
  }
}

/** FR-136: the GitLab settings of a project bound to `connection` (seeds and the create handler). */
export function gitlabGitSettings(options: {
  instance: Schemas['GitHostInstanceRefDto']
  repoId: string
  repoFullName: string
  binding: Schemas['GitBindingDto'] | null
  defaultBranch?: string
}): GitSettings {
  return gitSettings({
    provider: 'gitlab',
    repoFullName: options.repoFullName,
    defaultBranch: options.defaultBranch ?? 'main',
    instance: options.instance,
    externalRepoId: options.repoId,
    repoWebUrl: `${options.instance.baseUrl}/${options.repoFullName}`,
    binding: options.binding,
  })
}

/** Bitbucket Cloud as project settings show it (FR-136: a `git_host_instances` row, base URL NULL). */
export const BITBUCKET_CLOUD: Schemas['GitHostInstanceRefDto'] = {
  id: '0192d000-0000-7000-8000-00000000bb01',
  name: 'Bitbucket Cloud',
  baseUrl: 'https://bitbucket.org',
  enabled: true,
}

/** FR-136: the Bitbucket settings of a project bound to `connection` (seeds and the create handler). */
export function bitbucketGitSettings(options: {
  repoId: string
  repoFullName: string
  binding: Schemas['GitBindingDto'] | null
  defaultBranch?: string
  mergeStrategy?: Schemas['MergeStrategy']
}): GitSettings {
  return gitSettings({
    provider: 'bitbucket',
    repoFullName: options.repoFullName,
    defaultBranch: options.defaultBranch ?? 'main',
    instance: BITBUCKET_CLOUD,
    externalRepoId: options.repoId,
    repoWebUrl: `https://bitbucket.org/${options.repoFullName}`,
    binding: options.binding,
    mergeStrategy: options.mergeStrategy ?? 'tevrin_merges',
  })
}

/**
 * FR-136: the checks of binding a Bitbucket connection (create and Rebind): the caller's own (CREDENTIAL_NOT_OWNER),
 * valid (GIT_NOT_CONNECTED), with write access to the repository (FORBIDDEN on `fieldPrefix + repoId`).
 */
export function checkBitbucketBinding(
  callerId: string,
  connectionId: string | null | undefined,
  repoId: string,
  fieldPrefix: string,
): Response | Schemas['BitbucketConnectionDto'] {
  const onConnection = { errors: { [`${fieldPrefix}connectionId`]: ['Bind one of your own valid Bitbucket connections.'] } }
  const onRepo = { errors: { [`${fieldPrefix}repoId`]: ['Write access to the repository is required.'] } }
  const found = findBitbucketConnection(connectionId)
  if (!found) {
    return problem(404, 'NOT_FOUND', 'The connection was not found.', onConnection)
  }
  if (found.userId !== callerId) {
    return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connections.', onConnection)
  }
  if (found.connection.status !== 'valid') {
    return problem(409, 'GIT_NOT_CONNECTED', 'The Bitbucket connection is invalid. Reconnect it under Account → Connections, then bind it.', onConnection)
  }
  if (bitbucketDb.noWriteAccess.includes(repoId)) {
    return problem(403, 'FORBIDDEN', 'Your Bitbucket account needs write access to the repository to bind it.', onRepo)
  }
  return found.connection
}

/**
 * FR-136: the checks of binding a GitLab connection (create and Rebind): the caller's own (CREDENTIAL_NOT_OWNER), on
 * the repo's instance (VALIDATION on `fieldPrefix + connectionId`), valid on an enabled instance (GIT_NOT_CONNECTED),
 * and Developer access to the repo (FORBIDDEN).
 */
export function checkGitLabBinding(
  callerId: string,
  connectionId: string | null | undefined,
  instanceId: string | null | undefined,
  repoId: string,
  fieldPrefix: string,
): Response | Schemas['GitLabConnectionDto'] {
  const onConnection = { errors: { [`${fieldPrefix}connectionId`]: ['Bind one of your own valid GitLab connections.'] } }
  const onRepo = { errors: { [`${fieldPrefix}repoId`]: ['Developer access or higher is required.'] } }
  const found = findGitLabConnection(connectionId)
  if (!found) {
    return problem(404, 'NOT_FOUND', 'The connection was not found.', onConnection)
  }
  if (found.userId !== callerId) {
    return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connections.', onConnection)
  }
  const c = found.connection
  if (c.instanceId !== instanceId) {
    return validation({
      [`${fieldPrefix}connectionId`]: ["The connection is for a different GitLab instance than the project's repository."],
    })
  }
  if (c.status !== 'valid' || !c.instanceEnabled) {
    return problem(409, 'GIT_NOT_CONNECTED', 'The GitLab connection is invalid. Reconnect it under Account → Connections, then bind it.', onConnection)
  }
  if (gitlabDb.noDeveloperAccess.includes(repoId)) {
    return problem(403, 'FORBIDDEN', 'Your GitLab account needs developer (write) access to the repository to bind it.', onRepo)
  }
  return c
}

/** The instance as project settings show it. */
export function instanceRef(instanceId: string): Schemas['GitHostInstanceRefDto'] {
  const i = gitlabDb.instances.find((x) => x.id === instanceId)
  return {
    id: instanceId,
    name: i?.name ?? 'GitLab.com',
    baseUrl: i?.baseUrl ?? 'https://gitlab.com',
    enabled: i?.enabled ?? true,
  }
}

export const bindingOf = (
  c: Schemas['GitLabConnectionDto'] | Schemas['BitbucketConnectionDto'],
  user: { id: string; name: string },
): Schemas['GitBindingDto'] => ({
  connectionId: c.id,
  login: c.login,
  status: c.status,
  boundBy: { id: user.id, name: user.name },
})

/** In-memory projects backend for tests (reset after each test by src/test/setup.ts). */
export const projectsDb = {
  projects: [] as StoredProject[],
  /** System-level provider status (a project key makes a provider configured for that project). */
  providers: defaultProviders(),
  gitTestResult: { ok: true, reachable: true, writable: true, defaultBranchExists: true, reason: null } as Schemas['GitTestResultDto'],
  requests: [] as RecordedRequest[],
  /** FR-178 test knob: `false` makes `stackSource: infer` answer STACK_INFER_NO_CODE. */
  inferHasCode: true as boolean,
  /** FR-641 test knob: a new project's picked repository already has code. */
  scratchHasCode: false as boolean,
}

export function resetProjectsDb() {
  projectsDb.projects = []
  projectsDb.providers = defaultProviders()
  projectsDb.gitTestResult = { ok: true, reachable: true, writable: true, defaultBranchExists: true, reason: null }
  projectsDb.requests = []
  projectsDb.inferHasCode = true
  projectsDb.scratchHasCode = false
}

export const emptyState = (): StoredProject['state'] => ({
  artifacts: [
    { type: 'project_request', latestVersion: null, latestStatus: null, currentLockedVersion: null },
    { type: 'technical_specification', latestVersion: null, latestStatus: null, currentLockedVersion: null },
    { type: 'implementation_plan', latestVersion: null, latestStatus: null, currentLockedVersion: null },
  ],
  execution: { total: 0, pending: 0, inProgress: 0, completed: 0, rejected: 0, blocked: 0 },
  review: { cycle: 0, maxCycles: 3, latestScore: null, latestDecision: null, driftLevel: null, status: 'idle' },
})
