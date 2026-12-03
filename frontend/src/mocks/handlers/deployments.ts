/**
 * Settings → Deployment (FR-144–FR-146: targets, databases, env inventory, origin model) and deployments (FR-90,
 * FR-91, §4.15). Platform connections live in ./platform-connections (FR-142). These handlers follow the contract
 * (backend/openapi/api.json) and its error cases.
 *
 * FR-436: split by area under ./deployments/; this file is the one import path for tests and the handler list.
 */

import { deploymentRunHandlers } from './deployments/run-handlers'
import { deploymentSettingsHandlers } from './deployments/settings-handlers'

export {
  deploymentDb,
  GITHUB_APP_SETTINGS_URL,
  NETLIFY_INSTALL_URL,
  resetDeploymentDb,
  unknownAtPlatform,
  VERCEL_INSTALL_URL,
  vercelDb,
  type StoredVercelConnection,
} from './deployments/state'
export {
  bindingOf,
  deploymentOf,
  makeDatabase,
  makeTarget,
  seedDeployment,
  seedDeploymentSettings,
  seedEnvVar,
  seedGitHubPagesTargets,
  seedNetlifyRenderTargets,
  seedSupabaseBaas,
  seedVercelConnection,
} from './deployments/factories'
export { applyVercelSetup, seedDeploymentGroup, seedHostsFromComposition } from './deployments/jobs'
export {
  GITHUB_PAGES_PREVIEW_NOTE,
  makeRollout,
  makeRolloutStep,
  rolloutStepOf,
  seedPreviewEnvironment,
} from './deployments/preview'

/** The handlers in their original order (MSW uses the first match). */
export const deploymentHandlers = [...deploymentSettingsHandlers, ...deploymentRunHandlers]
