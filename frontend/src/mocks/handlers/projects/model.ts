import type { Schemas } from '../../../api/client'
import { compareSemVer, parseSemVer } from '../../../features/versions/semver'
import type { ProjectRole } from '../../../lib/permissions'
import { authDb, nextId } from '../auth'
import { bindCredential, connectionsDb } from '../connections'
import { keyedProviders } from '../../../features/projects/llm-provider-labels'
import { isLlmProviderEnabled } from '../llm'
import { pipelinesDb } from '../pipeline-store'
import { bindForProvider, projectLlmDto } from '../project-llm'
import { type Channel, emptyState, gitSettings, type LlmSettings, type Member, type Project, projectsDb, type ReleaseVersion, type State, type StoredChannel, type StoredMember, type StoredProject, type Summary } from './store'

/** FR-436: release versions, project seeds and the project, member, LLM, channel and state DTOs. */

/** A release version row for seeds (FR-62). */
export function makeReleaseVersion(overrides: Partial<ReleaseVersion> & Pick<ReleaseVersion, 'version'>): ReleaseVersion {
  const status = overrides.status ?? 'in_development'
  const released = status === 'released' || status === 'imported'
  return {
    id: nextId(),
    status,
    tag: released ? `v${overrides.version}` : null,
    tagPrefix: 'v',
    baseTag: null,
    baseCommitSha: null,
    mergeCommitSha: released ? 'abc1234def5678' : null,
    branchName: `aide/project/v${overrides.version}`,
    pullRequestUrl: null,
    checkpoints: { current: 1, max: 1 },
    presetId: null,
    presetVersion: null,
    // FR-129: the retired preset's name is its id (no preset ships any more).
    presetName: overrides.presetId ?? null,
    request: 'Track stock levels across warehouses.',
    startedBy: { id: null, name: 'Ada Owner', isSystem: false },
    createdAt: '2026-09-01T10:00:00Z',
    releasedAt: released ? '2026-09-10T10:00:00Z' : null,
    ...overrides,
  }
}

const byVersionDesc = (a: ReleaseVersion, b: ReleaseVersion) => {
  const pa = parseSemVer(a.version)
  const pb = parseSemVer(b.version)
  return pa && pb ? compareSemVer(pb, pa) : b.version.localeCompare(a.version)
}

/** §4.10: the version in development or awaiting merge, if any. */
export function developmentVersionOf(p: StoredProject): ReleaseVersion | undefined {
  return p.releaseVersions.find((v) => v.status === 'in_development' || v.status === 'awaiting_merge')
}

/** §4.10: the highest released or imported version, if any. */
export function releasedVersionOf(p: StoredProject): ReleaseVersion | undefined {
  return [...p.releaseVersions].filter((v) => v.status === 'released' || v.status === 'imported').sort(byVersionDesc)[0]
}

/** The release version the lifecycle state belongs to: the one in development, else the latest released. */
export function currentVersionOf(p: StoredProject): ReleaseVersion | undefined {
  return developmentVersionOf(p) ?? releasedVersionOf(p)
}

/** Every release version, highest first (GET /versions). */
export function releaseVersionsOf(p: StoredProject): ReleaseVersion[] {
  return [...p.releaseVersions].sort(byVersionDesc).map((v) => (v === currentVersionOf(p) ? { ...v, checkpoints: { ...v.checkpoints, current: p.checkpoint } } : v))
}

/** The current release version's id ('' when the project has none). */
export const currentVersionId = (p: StoredProject) => currentVersionOf(p)?.id ?? ''

/** The semver of one of the project's release versions ('' when unknown), e.g. ArtifactDto.releaseVersion (FR-59). */
export const releaseVersionName = (p: StoredProject, releaseVersionId: string | null) =>
  p.releaseVersions.find((v) => v.id === releaseVersionId)?.version ?? ''

/** FR-60: the next minor of the released version, else 0.1.0. */
export function suggestedNextVersion(p: StoredProject): string {
  const released = releasedVersionOf(p)
  const parsed = released ? parseSemVer(released.version) : null
  return parsed ? `${String(parsed.major)}.${String(parsed.minor + 1n)}.0` : '0.1.0'
}

/**
 * Seeds a project. `members` defaults to the signed-in user as Owner; pass `[]` for a project the user can't see.
 * Without `releaseVersions`, the project gets version 0.1.0: released when `status` is `released`, else in development.
 */
export function seedProject(
  overrides: Partial<Omit<StoredProject, 'members'>> & { members?: { userId: string; role: ProjectRole }[] } = {},
): StoredProject {
  const now = '2026-09-01T10:00:00Z'
  const { members, ...rest } = overrides
  const owner = authDb.currentUserId
  const project: StoredProject = {
    id: nextId(),
    name: 'Inventory tracker',
    slug: 'inventory-tracker',
    // FR-440: seeded projects are SDLC projects unless a test says otherwise.
    kind: 'sdlc',
    idea: 'Track stock levels across warehouses.',
    currentPhase: 'refinement',
    status: 'active',
    checkpoint: 1,
    approvalMode: 'advisory',
    complianceThreshold: 0.9,
    maxFilesPerStep: 20,
    maxReviewCycles: 3,
    maxBuildFixAttempts: 5,
    maxStepToolCalls: 80,
    maxParallelSteps: 1,
    tokenBudget: null,
    tokensUsed: 0,
    executionPaused: false,
    createdAt: now,
    updatedAt: now,
    git: gitSettings(),
    llm: { provider: 'anthropic', defaultModel: 'claude-opus-5-5', modelsByAgent: {}, agents: {}, hasApiKey: false, binding: null },
    channels: [],
    state: emptyState(),
    gates: [],
    events: [],
    artifacts: [],
    runs: [],
    refinementRounds: [],
    executionSteps: [],
    phaseAtVersion: {},
    releaseVersions: [],
    stackPacks: [],
    ...rest,
    members: (members ?? (owner ? [{ userId: owner, role: 'owner' as const }] : [])).map((m) => ({
      ...m,
      createdAt: now,
    })),
  }
  if (!rest.releaseVersions) {
    project.releaseVersions = [
      makeReleaseVersion({
        version: '0.1.0',
        status: project.status === 'released' ? 'released' : 'in_development',
        checkpoints: { current: project.checkpoint, max: project.checkpoint },
        request: project.idea,
      }),
    ]
  }
  projectsDb.projects.push(project)
  return project
}

export function slugify(name: string) {
  return name
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '')
}

/** FR-258: `maxBuildFixAttempts` is a whole number from 0 to 10 (absent or null: unchanged / the default). */
export function outOfBuildFixRange(value: number | null | undefined): boolean {
  return value != null && (!Number.isInteger(value) || value < 0 || value > 10)
}

/** FR-631: `maxStepToolCalls` is a whole number from 40 to 200 (absent or null: unchanged). */
export function outOfStepToolCallRange(value: number | null | undefined): boolean {
  return value != null && (!Number.isInteger(value) || value < 40 || value > 200)
}

/** FR-636: `maxParallelSteps` is 1, 2 or 3 (absent or null: unchanged). */
export function outOfParallelStepRange(value: number | null | undefined): boolean {
  return value != null && (!Number.isInteger(value) || value < 1 || value > 3)
}

export function roleOf(project: StoredProject, userId: string): ProjectRole | null {
  return project.members.find((m) => m.userId === userId)?.role ?? null
}

/** FR-129: the retired preset the current release version was migrated from (history; all null: none). */
function presetFields(p: StoredProject): Pick<Project, 'presetId' | 'presetName' | 'presetVersion'> {
  const v = currentVersionOf(p)
  return { presetId: v?.presetId ?? null, presetName: v?.presetId ?? null, presetVersion: v?.presetVersion ?? null }
}

export function projectDto(project: StoredProject, userId: string): Project {
  const p = project
  return {
    ...presetFields(p),
    id: p.id,
    name: p.name,
    slug: p.slug,
    idea: p.idea,
    currentPhase: p.currentPhase,
    status: p.status,
    checkpoint: p.checkpoint,
    releaseVersionId: currentVersionOf(p)?.id ?? null,
    releasedVersion: releasedVersionOf(p)?.version ?? null,
    developmentVersion: developmentVersionOf(p)?.version ?? null,
    approvalMode: p.approvalMode,
    complianceThreshold: p.complianceThreshold,
    maxFilesPerStep: p.maxFilesPerStep,
    maxReviewCycles: p.maxReviewCycles,
    maxBuildFixAttempts: p.maxBuildFixAttempts,
    maxStepToolCalls: p.maxStepToolCalls,
    maxParallelSteps: p.maxParallelSteps,
    tokenBudget: p.tokenBudget,
    tokensUsed: p.tokensUsed,
    executionPaused: p.executionPaused,
    myRole: roleOf(p, userId),
    createdAt: p.createdAt,
    updatedAt: p.updatedAt,
    deploymentsEnabled: p.deployment?.targets.some((t) => t.resourceId !== null || t.status !== 'not_configured') ?? false,
    stackPacks: p.stackPacks,
    previewMigrationsEnabled: p.previewMigrationsEnabled ?? false,
    kind: p.kind,
    description: p.description ?? null,
    pack: p.pack ?? null,
    // §4.102: the moved-to engine projects the caller can see (tests seed only visible ones).
    movedTo: p.movedTo ?? [],
  }
}

/**
 * FR-445, `ProjectPendingGates`: an SDLC project's pending gates are its release-version gates; an engine (or app)
 * project's are its pipeline runs' gates.
 */
export function pendingGatesOf(project: StoredProject): number {
  if (project.kind === 'sdlc') {
    return project.gates.filter((g) => g.status === 'pending').length
  }
  return pipelinesDb.runs
    .filter((r) => r.run.projectId === project.id)
    .reduce((n, r) => n + r.gates.filter((g) => g.status === 'pending').length, 0)
}

export function toSummary(project: StoredProject, userId: string): Summary {
  const { id, name, slug, currentPhase, status, checkpoint, approvalMode, createdAt, updatedAt } = project
  return {
    id,
    name,
    slug,
    currentPhase,
    status,
    checkpoint,
    releasedVersion: releasedVersionOf(project)?.version ?? null,
    developmentVersion: developmentVersionOf(project)?.version ?? null,
    approvalMode,
    createdAt,
    updatedAt,
    myRole: roleOf(project, userId),
    ...presetFields(project),
    stackPacks: project.stackPacks,
    kind: project.kind,
    description: project.description ?? null,
    pack: project.pack ?? null,
    pendingGates: pendingGatesOf(project),
  }
}

export function toMember(m: StoredMember): Member {
  const user = authDb.users.find((u) => u.id === m.userId)
  return {
    userId: m.userId,
    email: user?.email ?? 'unknown@example.com',
    name: user?.name ?? 'Unknown',
    avatarUrl: null,
    role: m.role,
    createdAt: m.createdAt,
  }
}

/** FR-79: a provider is configured for a project by an allowed system key or a bound connection of that provider. */
export function llmDto(project: StoredProject, canBind: boolean): LlmSettings {
  const binding = project.llm.binding
  // FR-157: only providers enabled on this server are listed. FR-607: agents, agentKeys and connections (project-llm).
  const providers = projectsDb.providers
    .filter((p) => isLlmProviderEnabled(p.provider))
    .map((p) => ({ ...p, configured: p.configured || binding?.provider === p.provider }))
  return projectLlmDto(project, canBind, providers)
}

/**
 * FR-159: the new project's LLM settings, bound to the chosen connection, or (a keyed provider without one) to the
 * caller's newest connection for it, as the API does.
 */
export function applyCreateLlm(project: StoredProject, llm: Schemas['CreateProjectLlmRequest'], userId: string) {
  project.llm.provider = llm.provider
  project.llm.defaultModel = llm.defaultModel.trim()
  project.llm.modelsByAgent = llm.modelsByAgent ?? {}
  // FR-606, FR-607: only the agents given a provider and model of their own; the rest follow the default.
  project.llm.agents = llm.agents ?? {}
  project.llm.binding = null
  const credential = llm.credentialId
    ? connectionsDb.credentials.find((c) => c.id === llm.credentialId)
    : keyedProviders.some((k) => k === llm.provider)
      ? connectionsDb.credentials.find((c) => c.userId === userId && c.provider === llm.provider)
      : undefined
  if (credential) {
    bindCredential(project, credential)
  }
  project.llm.hasApiKey = credential !== undefined
  // An agent's other provider is bound to the caller's newest valid connection for it (FR-607).
  for (const choice of Object.values(project.llm.agents)) {
    const own = connectionsDb.credentials.find((c) => c.userId === userId && c.provider === choice.provider && c.status !== 'invalid')
    if (choice.provider !== project.llm.provider && own) {
      bindForProvider(project, own)
    }
  }
}

const urlIsSecret = (type: Channel['type']) => type === 'slack' || type === 'teams'

/** Mirrors the backend's MaskUrl: `host/…`. */
export function maskUrl(url: string): string {
  try {
    return `${new URL(url).host}/…`
  } catch {
    return url
  }
}

export function channelDto(c: StoredChannel): Channel {
  return {
    id: c.id,
    type: c.type,
    target: urlIsSecret(c.type) ? maskUrl(c.secret ?? '') : c.target,
    hasSecret: c.secret !== null,
    events: [...c.events],
  }
}

const isHttpsUrl = (v: string | null | undefined): v is string => typeof v === 'string' && /^https:\/\/\S+$/.test(v.trim())

/** The notification rules of the API (backend ProjectSettingsRules.ValidateChannels / PlanChannel). */
export function planChannels(
  input: Schemas['NotificationChannelInput'][],
  saved: StoredChannel[],
): { channels: StoredChannel[] } | { errors: Record<string, string[]> } {
  const errors: Record<string, string[]> = {}
  const channels = input.map((c, i): StoredChannel => {
    const field = `channels[${String(i)}]`
    const fail = (key: string, message: string) => {
      errors[`${field}.${key}`] = [message]
    }
    const existing = saved.find((e) => e.id === c.id)
    const keepable = !c.clearSecret && existing?.secret != null && existing.type === c.type
    const target = c.target?.trim() ?? ''
    const sent = c.secret ?? null
    if (sent !== null && c.clearSecret) {
      fail('secret', 'Send either secret or clearSecret, not both.')
    } else if (sent !== null && !sent.trim()) {
      fail('secret', "The secret can't be blank. Send clearSecret to remove it.")
    }
    const stored: StoredChannel = { id: existing?.id ?? nextId(), type: c.type, target, secret: null, events: c.events }
    if (c.type === 'email') {
      if (!/^\S+@\S+\.\S+$/.test(target)) {
        fail('target', 'Use an email address.')
      }
    } else if (c.type === 'webhook') {
      if (!isHttpsUrl(target)) {
        fail('target', 'Use an https:// URL.')
      }
      // FR-47, NFR-SEC: webhook bodies are always signed, so a webhook needs a sent or kept signing secret.
      stored.secret = sent ?? (keepable ? (existing.secret ?? null) : null)
      if (sent === null && !keepable) {
        fail('secret', 'Enter a signing secret: webhook bodies are always HMAC-signed.')
      }
    } else {
      const label = c.type === 'slack' ? 'Slack' : 'Teams'
      stored.target = ''
      if (sent !== null) {
        if (!isHttpsUrl(sent)) {
          fail('secret', `Use the https:// incoming-webhook URL from ${label}.`)
        }
        stored.secret = sent.trim()
      } else if (/^[a-z]+:\/\//i.test(target)) {
        if (!isHttpsUrl(target)) {
          fail('target', 'Use an https:// URL.')
        }
        stored.secret = target
      } else if (keepable) {
        stored.secret = existing.secret
      } else {
        fail('secret', `Enter the ${label} incoming-webhook URL.`)
      }
    }
    return stored
  })
  return Object.keys(errors).length > 0 ? { errors } : { channels }
}

/**
 * ExecutionRunStatus as the backend derives it from the current plan's counts (blocked > completed > paused >
 * running > idle); `executionStarted` stands in for the runner's queued work between two steps (FR-31, FR-37).
 */
export function executionRunStatus(p: StoredProject): Schemas['ExecutionRunStatus'] {
  const c = p.state.execution
  if (c.blocked > 0) {
    return 'blocked'
  }
  if (c.total > 0 && c.completed === c.total) {
    return 'completed'
  }
  if (p.executionPaused) {
    return 'paused'
  }
  return (p.executionStarted ?? (c.inProgress > 0 || c.rejected > 0)) ? 'running' : 'idle'
}

/** FR-36: /state's pull request summary, or null until one is recorded. */
function pullRequestSummary(pr: Schemas['PullRequestDto'] | null | undefined): Schemas['PullRequestSummaryDto'] | null {
  if (!pr) {
    return null
  }
  const { provider, baseBranch, headBranch, number, url, openedAt } = pr
  return { provider, baseBranch, headBranch, number, url, openedAt }
}

/** FR-150, FR-151: the production deployment a component serves now: its newest ready production row. */
export function currentDeploymentOf(
  p: StoredProject,
  component: Schemas['DeploymentComponent'],
): Schemas['DeploymentDto'] | undefined {
  return (p.deployments ?? [])
    .filter((d) => d.target === 'production' && d.status === 'ready' && d.component === component)
    .reduce<Schemas['DeploymentDto'] | undefined>((best, d) => (!best || d.createdAt > best.createdAt ? d : best), undefined)
}

/** FR-151: /state's production URL of each set-up target (the current deployment's, else the target's own). */
function productionUrlsOf(p: StoredProject): Schemas['ComponentProductionUrlDto'][] {
  return (p.deployment?.targets ?? [])
    .filter((t) => t.resourceId !== null)
    .map((t) => {
      const current = currentDeploymentOf(p, t.component)
      return { component: t.component, provider: t.provider, url: current?.url ?? t.productionUrl, deploymentId: current?.id ?? null }
    })
}

/** GET /state for a stored project; `pendingGates` comes from its gates. */
export function stateDto(p: StoredProject): State {
  return {
    projectId: p.id,
    phase: p.currentPhase,
    status: p.status,
    checkpoint: p.checkpoint,
    releaseVersionId: currentVersionOf(p)?.id ?? null,
    releasedVersion: releasedVersionOf(p)?.version ?? null,
    developmentVersion: developmentVersionOf(p)?.version ?? null,
    suggestedNextVersion: suggestedNextVersion(p),
    executionPaused: p.executionPaused,
    executionStatus: executionRunStatus(p),
    productionUrls: productionUrlsOf(p),
    ...p.state,
    pendingGates: p.gates
      .filter((g) => g.status === 'pending')
      .map(({ id, type, createdAt, overdue }) => ({ id, type, createdAt, overdue })),
    tokensUsed: p.tokensUsed,
    tokenBudget: p.tokenBudget,
    pullRequest: pullRequestSummary(p.pullRequest),
    latestRelease: latestReleaseSummary(p.releases),
    latestDeployment: [...(p.deployments ?? [])].sort((a, b) => b.createdAt.localeCompare(a.createdAt))[0] ?? null,
  }
}

/** FR-42, FR-43: /state's latest release attempt, or null before the first. */
function latestReleaseSummary(releases: Schemas['ReleaseDto'][] | undefined): Schemas['ReleaseSummaryDto'] | null {
  const latest = releases?.at(-1)
  if (!latest) {
    return null
  }
  const { id, releaseVersionId, checkpoint, status, tag, startedAt } = latest
  const { pullRequestUrl, githubReleaseUrl, awaitingMergeSince, mergeReasons, mergeStrategy } = latest
  return {
    id,
    releaseVersionId,
    checkpoint,
    status,
    tag,
    startedAt,
    pullRequestUrl,
    githubReleaseUrl,
    awaitingMergeSince,
    mergeReasons,
    mergeStrategy,
  }
}

export type Access = { project: StoredProject; userId: string; level: 'owner' | 'contributor' | 'viewer' | 'admin' } | Response
