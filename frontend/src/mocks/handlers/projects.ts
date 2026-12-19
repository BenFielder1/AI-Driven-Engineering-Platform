/**
 * Projects, members and project settings (FR-8, FR-9, FR-10): the in-memory store, seeds, DTOs and handlers.
 *
 * FR-436: split by area under ./projects/; this file is the one import path for tests and the other handlers.
 */

export {
  BITBUCKET_CLOUD,
  bitbucketGitSettings,
  gitDto,
  gitlabGitSettings,
  gitSettings,
  instanceRef,
  projectsDb,
  repoVcsOfProject,
  resetProjectsDb,
  type RecordedRequest,
  type StoredAgentRun,
  type StoredChannel,
  type StoredComplianceReport,
  type StoredDeploymentSettings,
  type StoredEnvVar,
  type StoredExecutionStep,
  type StoredProject,
  type StoredRefinementRound,
  type StoredStack,
} from './projects/store'
export {
  currentDeploymentOf,
  currentVersionId,
  currentVersionOf,
  developmentVersionOf,
  executionRunStatus,
  llmDto,
  makeReleaseVersion,
  maskUrl,
  projectDto,
  releasedVersionOf,
  releaseVersionName,
  releaseVersionsOf,
  roleOf,
  seedProject,
  stateDto,
  suggestedNextVersion,
  type Access,
} from './projects/model'
export { access, forbidden, isOwnerLevel, ownerMutation, record } from './projects/access'
export { projectHandlers } from './projects/handlers'
export { engineProjectHandlers, officialPack, officialPackCatalog, officialPackRows, seedEngineProject } from './projects/engine-projects'
