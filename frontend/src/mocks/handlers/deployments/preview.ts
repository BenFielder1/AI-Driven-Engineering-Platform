import type { Schemas } from '../../../api/client'
import { nextId } from '../auth'
import { currentVersionOf, type StoredProject } from '../projects'
import type { DatabaseProvider } from './factories'
import { type Deployment, type PreviewEnvironment, previewEnvironments, type Rollout, type RolloutStep, type StoredPreview } from './state'

/** FR-436: the preview environment and its rollouts (FR-147, FR-148, FR-149). */

/** The note the API gives a GitHub Pages frontend in a preview rollout (FR-147). */
export const GITHUB_PAGES_PREVIEW_NOTE = 'GitHub Pages has no preview deployments, so the frontend preview is skipped.'

/** One rollout step: a pending step of the given kind unless overridden. */
export function makeRolloutStep(step: Schemas['RolloutStepKind'], overrides: Partial<RolloutStep> = {}): RolloutStep {
  return {
    step,
    state: 'pending',
    provider: null,
    deploymentId: null,
    status: null,
    url: null,
    inspectorUrl: null,
    buildLogTail: null,
    errorCode: null,
    errorMessage: null,
    migrationRunId: null,
    note: null,
    canRedeploy: false,
    ...overrides,
  }
}

/** A rollout of the current version's branch: a running preview rollout with no steps unless overridden. */
export function makeRollout(p: StoredProject, overrides: Partial<Rollout> = {}): Rollout {
  const version = currentVersionOf(p)
  return {
    rolloutId: nextId(),
    environment: 'preview',
    state: 'running',
    releaseVersionId: version?.id ?? '',
    releaseId: null,
    gitRef: version?.branchName ?? 'aide/project/v0.1.0',
    gitSha: '7c1d8e7b6a5f4e3d2c1b0a9f8e7d6c5b4a3f2a9c',
    errorCode: null,
    errorMessage: null,
    steps: [],
    requestedAt: '2026-09-05T10:00:00Z',
    ...overrides,
  }
}

/**
 * FR-147: seeds the project's preview environment. `progression` are the rollouts the next GETs return one at a time
 * (the last one stays), so a test can watch a running rollout finish.
 */
export function seedPreviewEnvironment(p: StoredProject, env: Partial<PreviewEnvironment> = {}, progression: Rollout[] = []) {
  const stored: StoredPreview = {
    env: { current: null, notes: [], databaseDiverged: false, divergedMessage: null, ...env },
    progression: [...progression],
  }
  previewEnvironments.set(p.id, stored)
  return stored.env
}

const isActive = (status: Schemas['DeploymentStatus']) => status === 'queued' || status === 'building'

/** A step's state from a deployment's status. */
const stepStateOf = (status: Schemas['DeploymentStatus']): Schemas['RolloutStepState'] =>
  status === 'ready' ? 'succeeded' : status === 'error' ? 'failed' : status === 'canceled' ? 'skipped' : 'running'

/** A rollout's state from its steps (blocked and canceled are only ever seeded). */
function rolloutStateOf(steps: readonly RolloutStep[]): Schemas['RolloutState'] {
  if (steps.some((s) => s.state === 'failed')) {
    return 'failed'
  }
  return steps.some((s) => s.state === 'pending' || s.state === 'running') ? 'running' : 'succeeded'
}

/** A deployment step from a deployment row (`canRedeploy` once it finished). */
export function rolloutStepOf(d: Deployment): RolloutStep {
  return makeRolloutStep(d.component, {
    state: stepStateOf(d.status),
    provider: d.provider,
    deploymentId: d.id,
    status: d.status,
    url: d.url,
    inspectorUrl: d.inspectorUrl,
    buildLogTail: d.buildLogTail,
    errorCode: d.errorCode,
    errorMessage: d.errorMessage,
    canRedeploy: !isActive(d.status),
  })
}

/**
 * Without a seeded environment, the newest preview rollout is built from the current version's preview deployments:
 * one step per component that has one (backend first), as the API does for a 0.2.0 single-Vercel project.
 */
function derivedPreview(p: StoredProject): PreviewEnvironment {
  const version = currentVersionOf(p)
  const previews = [...(p.deployments ?? [])]
    .filter((d) => d.target === 'preview' && (!version || d.releaseVersionId === version.id))
    .sort((x, y) => y.createdAt.localeCompare(x.createdAt))
  const newest = previews[0]
  if (!newest) {
    return { current: null, notes: [], databaseDiverged: false, divergedMessage: null }
  }
  const steps = (['backend', 'frontend'] as const)
    .map((c) => previews.find((d) => d.component === c))
    .filter((d): d is Deployment => d !== undefined)
    .map(rolloutStepOf)
  return {
    current: makeRollout(p, {
      rolloutId: newest.id,
      state: rolloutStateOf(steps),
      gitRef: newest.gitRef,
      gitSha: newest.gitSha,
      releaseVersionId: newest.releaseVersionId,
      steps,
      requestedAt: newest.createdAt,
    }),
    notes: [],
    databaseDiverged: false,
    divergedMessage: null,
  }
}

export function previewOf(p: StoredProject): PreviewEnvironment {
  const stored = previewEnvironments.get(p.id)
  if (!stored) {
    return derivedPreview(p)
  }
  const next = stored.progression.shift()
  if (next) {
    stored.env.current = next
  }
  return stored.env
}

/** FR-148: how the reset is done on each database host. */
export const resetMethods: Record<DatabaseProvider, Schemas['PreviewResetMethod']> = {
  supabase: 'reset_schema',
  render: 'reset_schema_external',
  railway: 'manual',
  external: 'reset_schema_external',
  fake: 'reset_schema',
}
