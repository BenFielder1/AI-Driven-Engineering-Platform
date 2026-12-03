import type { Schemas } from '../../../api/client'
import type { StoredPlatformConnection } from '../platform-connections'

/** FR-436: the deployment mocks' shared state and types. Import from ../deployments, not from here. */

export type Deployment = Schemas['DeploymentDto']
export type Settings = Schemas['DeploymentSettingsDto']
export type Target = Schemas['DeploymentTargetDto']
export type Component = Schemas['DeploymentComponent']
export type Provider = Schemas['DeploymentProvider']
export type EnvRow = Schemas['DeploymentEnvVarDto']

/** A stored Vercel connection (a platform connection with provider `vercel`). */
export type StoredVercelConnection = StoredPlatformConnection

export const VERCEL_INSTALL_URL = 'https://github.com/apps/vercel/installations/new'
export const NETLIFY_INSTALL_URL = 'https://github.com/apps/netlify/installations/new'
/** FR-143: the Tevrin GitHub App's settings page (PLATFORM_PERMISSION_MISSING `installUrl`). */
export const GITHUB_APP_SETTINGS_URL = 'https://github.com/settings/apps/tevrin-test'

/** In-memory deployment platforms for tests (reset after each test by src/test/setup.ts). */
export const deploymentDb = {
  /** Platforms unreachable: target changes answer 502 UPSTREAM_ERROR. */
  down: false,
  /** The platform's Git app can't see the repo: the wizard answers 409, a target's setup job fails with it. */
  gitNotConnected: false,
  /** A plan restriction: the wizard answers 409 PLATFORM_PLAN_LIMIT, a target's setup job fails with it. */
  planLimit: false,
  /** FR-143: the Tevrin GitHub App lacks Pages: setting up GitHub Pages answers 409 PLATFORM_PERMISSION_MISSING. */
  pagesPermissionMissing: false,
  /** Pushing env vars fails: PUT saves the value with syncError and answers 502. */
  envSyncFails: false,
  /** A platform can't delete env vars: DELETE answers 502 and keeps the variable. */
  envDeleteFails: false,
  /** FR-152: the next database provisioning job fails with this code and message. */
  provisioningFailure: null as { errorCode: string; errorMessage: string } | null,
  /** FR-148: a preview rollout or reset is running: the preview database reset answers 409 INVALID_STATE. */
  previewResetBusy: false,
  /** FR-190: a group's project names already in the workspace: creating one answers 409 PLATFORM_RESOURCE_EXISTS. */
  existingProjectNames: [] as string[],
  /** FR-190: this part fails the group's job (once; Retry creates it). */
  groupPartFailure: null as Schemas['DeploymentPart'] | null,
  /** FR-191: the new connection can't reach the shared project: a rebind answers 502 PLATFORM_ERROR. */
  rebindUnreachable: false,
}

/** Deployments the platform never reported (tests add ids): `unknown_at_platform` (FR-151). */
export const unknownAtPlatform = new Set<string>()

/** The 0.2.0 name of the knobs (the wizard's Vercel flow). */
export const vercelDb = deploymentDb

export function resetDeploymentDb() {
  deploymentDb.down = false
  deploymentDb.gitNotConnected = false
  deploymentDb.planLimit = false
  deploymentDb.pagesPermissionMissing = false
  deploymentDb.envSyncFails = false
  deploymentDb.envDeleteFails = false
  deploymentDb.provisioningFailure = null
  deploymentDb.previewResetBusy = false
  deploymentDb.existingProjectNames = []
  deploymentDb.groupPartFailure = null
  deploymentDb.rebindUnreachable = false
  unknownAtPlatform.clear()
  previewEnvironments.clear()
}

// ---- Preview environment and rollouts (FR-147, FR-148, FR-149) ----

export type Rollout = Schemas['RolloutDto']
export type RolloutStep = Schemas['RolloutStepDto']
export type PreviewEnvironment = Schemas['PreviewEnvironmentDto']

/** A seeded preview environment, and the rollouts the next GETs return in turn (a progressing rollout). */
export interface StoredPreview {
  env: PreviewEnvironment
  progression: Rollout[]
}

/** Seeded preview environments by project id (cleared by resetDeploymentDb). */
export const previewEnvironments = new Map<string, StoredPreview>()
