import { adminHandlers } from './admin'
import { analysisHandlers } from './analysis'
import { appAccessHandlers } from './app-access'
import { appLlmHandlers } from './app-llm'
import { appRunHandlers } from './app-runs'
import { appWebhookHandlers } from './app-webhooks'
import { appHandlers } from './apps'
import { artifactHandlers } from './artifacts'
import { authHandlers } from './auth'
import { bitbucketHandlers } from './bitbucket'
import { connectionHandlers } from './connections'
import { deploymentHandlers } from './deployments'
import { engineRunControlHandlers } from './engine-run-control'
import { executionHandlers } from './execution'
import { githubHandlers } from './github'
import { gitlabHandlers } from './gitlab'
import { refinementHandlers } from './refinement'
import { releaseHandlers } from './release'
import { healthHandlers } from './health'
import { lifecycleHandlers } from './lifecycle'
import { llmHandlers } from './llm'
import { marketplaceHandlers } from './marketplace'
import { migrationHandlers } from './migrations'
import { outcomeHandlers } from './outcomes'
import { notificationHandlers } from './notifications'
import { notificationSettingsHandlers } from './notification-settings'
import { engineConstructHandlers } from './engine-constructs'
import { pipelineGateHandlers } from './pipeline-gates'
import { pipelineGraphHandlers } from './pipeline-graph'
import { pipelineHandlers } from './pipelines'
import { platformConnectionHandlers } from './platform-connections'
import { projectArtifactHandlers } from './project-artifacts'
import { engineProjectHandlers, projectHandlers } from './projects'
import { reviewHandlers } from './review'
import { runHandlers } from './runs'
import { stackHandlers } from './stack'
import { trackerHandlers } from './trackers'
import { userPackCopyHandlers } from './user-pack-copies'
import { userPackRuleHandlers } from './user-pack-rules'
import { userPackToolHandlers } from './user-pack-tools'
import { userPackHandlers } from './user-packs'
import { versionHandlers } from './versions'

export const handlers = [
  ...healthHandlers,
  ...authHandlers,
  ...stackHandlers,
  ...projectHandlers,
  // 1.0.0 FR-441: POST /api/engine-projects.
  ...engineProjectHandlers,
  // 1.0.0 FR-452–FR-466: the user pack API, a user pack's draft pipelines and PACK_INVALID (before the registry
  // and run-control handlers, which they fall through to for every other project).
  ...userPackHandlers,
  ...userPackCopyHandlers,
  // 1.0.0 FR-455, FR-457: a user pack's secrets and the tool test.
  ...userPackToolHandlers,
  ...userPackRuleHandlers,
  // 1.0.0 FR-486–FR-488, FR-523: app access, the publisher's view, block and unblock, an app's secret values.
  ...appAccessHandlers,
  // 1.0.0 FR-497: an app's LLM binding.
  ...appLlmHandlers,
  // 1.0.0 FR-500: an app's runs and workspaces.
  ...appRunHandlers,
  // 1.0.0 FR-498: an app's webhooks and their deliveries.
  ...appWebhookHandlers,
  // 1.0.0 FR-479–FR-485: publishing a user pack, its listing and invites, and the marketplace.
  ...marketplaceHandlers,
  // 1.0.0 FR-472–FR-475: developer apps, their credentials and initial access tokens.
  ...appHandlers,
  ...connectionHandlers,
  ...llmHandlers,
  ...platformConnectionHandlers,
  ...trackerHandlers,
  ...deploymentHandlers,
  ...migrationHandlers,
  ...githubHandlers,
  ...gitlabHandlers,
  ...bitbucketHandlers,
  ...lifecycleHandlers,
  // Before artifactHandlers: the stack_profile cases of the generic artifact routes (FR-183).
  ...analysisHandlers,
  ...artifactHandlers,
  ...runHandlers,
  // 0.8.0 FR-363, FR-364: construct fixture definitions and map items (before pipelineHandlers, which 404 unknown hashes).
  ...engineConstructHandlers,
  // 0.7.0 FR-299–FR-303: the engine's pipeline routes.
  ...pipelineHandlers,
  // 1.0.0 FR-449: a definition's graph, derived from the definition the mocks serve for that hash.
  ...pipelineGraphHandlers,
  // 0.7.0 FR-302, FR-307: the gate inbox and the engine's gate decisions.
  ...pipelineGateHandlers,
  // 0.8.0 FR-362, FR-365, FR-366: start run, submit input, agent feedback, schedules and webhooks.
  ...engineRunControlHandlers,
  // 0.9.0 FR-372 (0.8.0 FR-352): project-scope artifact versions for the Pipeline tab's Project artifacts.
  ...projectArtifactHandlers,
  // 0.9.0 FR-374, FR-375: a run's outcome scores and the declared record form.
  ...outcomeHandlers,
  ...refinementHandlers,
  ...executionHandlers,
  ...reviewHandlers,
  ...releaseHandlers,
  ...versionHandlers,
  ...notificationHandlers,
  // 1.1.0 FR-591, FR-592: notification rules and personal channels.
  ...notificationSettingsHandlers,
  ...adminHandlers,
]
