import type { Path } from 'react-hook-form'

import type { Schemas } from '../../api/client'
import { isApiError } from '../../lib/errors'
import { GROUP_NAME_MAX_LENGTH } from '../deployments/host-setup-body'
import { suggestVercelProjectName } from '../deployments/vercel-project-rules'
import { stackFieldOfKey } from '../stack/stack-model'
import { parsePicks, toSourceImportRequest } from '../trackers/tracker-picks'
import { normalizeVersion } from '../versions/semver'
import { agentKeys } from './labels'
import { releasedTagOf, toBudget, wizardAgentModelFields, wizardAgentProviderFields, wizardAgentWireKeys, type WizardValues } from './schemas'
import { deploymentFieldIds } from './wizard-deployment-ids'
import { hostFieldIds, hostFieldNames, type HostSlot } from './wizard-host-fields'
import { llmFieldIds, llmFields, toLlmRequest } from './wizard-llm'
import { toWizardStackRequest, wizardStackFieldIds, wizardStackFieldList, wizardStackFields } from './wizard-stack'

/** FR-436: the wizard's steps, field ids, server-error mapping and the create request built from its values. */

export type Field = Path<WizardValues>
export type Source = WizardValues['source']

export const fieldIds: Record<Field, string> = {
  source: 'project-source',
  name: 'project-name',
  idea: 'project-idea',
  sourceImports: 'project-source-imports',
  approvalMode: 'project-approval-mode',
  complianceThreshold: 'project-threshold',
  maxFilesPerStep: 'project-max-files',
  maxReviewCycles: 'project-max-cycles',
  maxBuildFixAttempts: 'project-max-build-fix-attempts',
  tokenBudget: 'project-token-budget',
  gitMode: 'project-git-provider',
  repoUrl: 'project-repo-url',
  defaultBranch: 'project-default-branch',
  gitToken: 'project-git-token',
  repoFullName: 'project-repo-search',
  installationId: 'project-repo-search',
  gitlabConnectionId: 'project-gitlab-connection',
  gitlabInstanceId: 'project-gitlab-connection',
  gitlabRepoId: 'project-repo-search',
  bitbucketConnectionId: 'project-bitbucket-connection',
  bitbucketRepoId: 'project-repo-search',
  repoHasCode: 'project-repo-search',
  initialVersion: 'project-initial-version',
  releasedTag: 'project-released-tag',
  releasedVersion: 'project-released-tag',
  developmentVersion: 'project-development-version',
  localSourcePath: 'project-local-source-path',
  stackDetection: 'project-stack-kind',
  ...wizardStackFieldIds,
  ...deploymentFieldIds,
  ...hostFieldIds,
  stackSeparateParts: 'project-stack-separate-parts',
  hostWindows: 'project-host-windows',
  hostClearedOrigin: 'project-host-cleared-origin',
  hostOriginNote: 'project-host-origin-note',
  ...llmFieldIds,
}

/**
 * SPEC §7 order: Source → Idea (or Request) → Repository → Version → Stack (FR-114) → Configuration → Deployment
 * (FR-88, optional; the Stack step's hosts for a composed stack) → Review & create.
 */
export const stepKeys = ['source', 'idea', 'repository', 'version', 'stack', 'configuration', 'deployment', 'review'] as const
export type StepKey = (typeof stepKeys)[number]

export const stepFields: Record<StepKey, readonly Field[]> = {
  source: ['source'],
  idea: ['name', 'idea'],
  repository: ['gitMode', 'gitlabConnectionId', 'bitbucketConnectionId', 'repoFullName', 'repoUrl', 'defaultBranch', 'gitToken', 'releasedTag', 'localSourcePath'],
  version: ['initialVersion', 'developmentVersion'],
  stack: ['stackKind', ...wizardStackFieldList],
  configuration: ['approvalMode', 'complianceThreshold', 'maxFilesPerStep', 'maxReviewCycles', 'maxBuildFixAttempts', 'tokenBudget', ...llmFields],
  deployment: ['deploymentMode', 'vercelConnectionId', 'vercelProjectMode', 'vercelProjectName', 'vercelRootDirectory', 'vercelProjectId', ...hostFieldNames],
  review: [],
}

export function stepTitle(key: StepKey, source: Source, stackKind?: WizardValues['stackKind']): string {
  switch (key) {
    case 'source':
      return 'Source'
    case 'idea':
      return source === 'import' ? 'Request' : 'Project idea'
    case 'repository':
      return 'Repository'
    case 'version':
      return 'Version'
    case 'stack':
      return 'Stack'
    case 'configuration':
      return 'Configuration'
    case 'deployment':
      // FR-178: with Infer, deployment is set up on the Analysis page.
      return stackKind === 'infer' ? 'Deployment (on the Analysis page)' : 'Deployment'
    case 'review':
      return 'Review & create'
  }
}

export const stepIndex = (key: StepKey) => stepKeys.indexOf(key)
export const LAST_STEP = stepKeys.length - 1

/**
 * A server VALIDATION key → wizard field: the map below, or a `stack.*` key of the composition (FR-114, FR-119).
 * `git.connectionId` is the chosen host's connection (GitLab or Bitbucket, FR-136).
 */
export function wizardFieldOfKey(key: string, gitMode: WizardValues['gitMode']): Field | undefined {
  const lower = key.toLowerCase()
  const mapped = serverFieldMap[lower]
  if (mapped === 'gitlabConnectionId' && gitMode === 'bitbucket') {
    return 'bitbucketConnectionId'
  }
  if (mapped) {
    return mapped
  }
  const stackField = lower.startsWith('stack.') ? stackFieldOfKey(lower) : undefined
  return stackField ? wizardStackFields[stackField] : undefined
}

/** Server VALIDATION keys (camelCase, possibly `git.`/`import.`-prefixed) → wizard fields. */
const serverFieldMap: Record<string, Field> = {
  source: 'source',
  name: 'name',
  idea: 'idea',
  approvalmode: 'approvalMode',
  compliancethreshold: 'complianceThreshold',
  maxfilesperstep: 'maxFilesPerStep',
  maxreviewcycles: 'maxReviewCycles',
  maxbuildfixattempts: 'maxBuildFixAttempts',
  tokenbudget: 'tokenBudget',
  'git.mode': 'gitMode',
  'git.provider': 'gitMode',
  'git.repourl': 'repoUrl',
  'git.defaultbranch': 'defaultBranch',
  'git.token': 'gitToken',
  'git.installationid': 'repoFullName',
  'git.repofullname': 'repoFullName',
  'git.localsourcepath': 'localSourcePath',
  // FR-132, FR-135, FR-136: the GitLab or Bitbucket binding (the connection, GitLab's instance) and the picked repository.
  'git.instanceid': 'gitlabConnectionId',
  'git.connectionid': 'gitlabConnectionId',
  'git.repoid': 'repoFullName',
  git: 'gitMode',
  initialversion: 'initialVersion',
  version: 'initialVersion',
  import: 'developmentVersion',
  'import.developmentversion': 'developmentVersion',
  'import.releasedtag': 'releasedTag',
  // FR-114: `stack.*` keys map through stackFieldOfKey; `stack` itself is the kind.
  stack: 'stackKind',
  deployment: 'deploymentMode',
  // A Local project without the Fake provider: VALIDATION on the deployment (FR-88).
  provider: 'deploymentMode',
  'deployment.provider': 'deploymentMode',
  'deployment.connectionid': 'vercelConnectionId',
  'deployment.vercelprojectid': 'vercelProjectId',
  'deployment.create': 'vercelProjectName',
  'deployment.create.name': 'vercelProjectName',
  'deployment.create.rootdirectory': 'vercelRootDirectory',
  // FR-159: the AI model section.
  llm: 'llmProvider',
  'llm.provider': 'llmProvider',
  'llm.credentialid': 'llmCredentialId',
  'llm.defaultmodel': 'llmDefaultModel',
  'llm.modelsbyagent': 'llmModelIdeaRefinement',
  // Per-agent models (`llm.modelsByAgent.codeGenerator` → the Code generator field).
  ...Object.fromEntries(
    Object.entries(wizardAgentModelFields).map(([agent, field]) => [`llm.modelsbyagent.${agent.toLowerCase()}`, field]),
  ),
  // FR-607: an agent's own choice (`llm.agents.code_review[.model]` → its provider or model field).
  ...Object.fromEntries(
    agentKeys.flatMap((agent) => {
      const key = `llm.agents.${wizardAgentWireKeys[agent]}`
      const provider = wizardAgentProviderFields[agent]
      return [
        [key, provider],
        [`${key}.provider`, provider],
        [`${key}.model`, wizardAgentModelFields[agent]],
      ]
    }),
  ),
}

/**
 * Which part of the request a CREDENTIAL_NOT_OWNER / NOT_FOUND / GIT_NOT_CONNECTED / FORBIDDEN on create is about.
 * The ProblemDetails `errors` key says so first (`llm.credentialId`, `git.connectionId` / `git.repoId`,
 * `deployment.connectionId`). Without one, the server's check order decides: the AI model section's connection
 * (PlanLlmAsync) when one is chosen, then the Vercel connection when Vercel is chosen, then the GitLab or Bitbucket
 * binding and repository (FR-136). For the other hosts: a PAT import's repository is the likely 404, else the LLM credential.
 */
export function credentialErrorTarget(error: unknown, v: WizardValues, importing: boolean): 'llm' | 'git' | 'deployment' | 'other' {
  const keys = isApiError(error) ? Object.keys(error.fieldErrors).map((k) => k.toLowerCase()) : []
  if (keys.some((k) => k.startsWith('llm'))) {
    return 'llm'
  }
  if (keys.some((k) => k.startsWith('git'))) {
    return 'git'
  }
  if (keys.some((k) => k.startsWith('deployment'))) {
    return 'deployment'
  }
  if (keys.length > 0) {
    return 'other'
  }
  // Only a credential can be another user's or missing: GIT_NOT_CONNECTED and FORBIDDEN are about the repository.
  const credentialCode = isApiError(error, 'CREDENTIAL_NOT_OWNER') || isApiError(error, 'NOT_FOUND')
  if (credentialCode && v.llmCredentialId) {
    return 'llm'
  }
  if (credentialCode && v.stackKind === 'general' && v.deploymentMode === 'vercel') {
    return 'deployment'
  }
  if (v.gitMode === 'gitlab' || v.gitMode === 'bitbucket') {
    return 'git'
  }
  return importing && v.gitMode === 'github_pat' ? 'other' : 'llm'
}

export function firstStepWithError(errors: Partial<Record<Field, unknown>>): number {
  const index = stepKeys.findIndex((k) => stepFields[k].some((f) => errors[f]))
  return index === -1 ? LAST_STEP : index
}

/** FR-86: `git` per mode; `mode` only (the 0.1.0 `provider` alias is deprecated). */
function toGitRequest(v: WizardValues): Schemas['CreateProjectGitRequest'] {
  const defaultBranch = v.defaultBranch.trim()
  switch (v.gitMode) {
    case 'github_app':
      return { mode: 'github_app', installationId: Number(v.installationId), repoFullName: v.repoFullName, defaultBranch }
    case 'github_pat':
      return { mode: 'github_pat', repoUrl: v.repoUrl.trim(), defaultBranch, token: v.gitToken ? v.gitToken : null }
    case 'gitlab':
      // FR-132, FR-136: the picked project on its instance, bound to the caller's own connection.
      return {
        mode: 'gitlab',
        instanceId: v.gitlabInstanceId,
        connectionId: v.gitlabConnectionId,
        repoId: v.gitlabRepoId,
        repoFullName: v.repoFullName,
        defaultBranch,
      }
    case 'bitbucket':
      // FR-135, FR-136: the picked repository (its `{uuid}` and `workspace/slug`), bound to the caller's own connection.
      return {
        mode: 'bitbucket',
        connectionId: v.bitbucketConnectionId,
        repoId: v.bitbucketRepoId,
        repoFullName: v.repoFullName,
        defaultBranch,
      }
    case 'local':
      // FR-73: a Local import names the existing repository on the server (development and E2E only).
      return v.source === 'import'
        ? { mode: 'local', defaultBranch, localSourcePath: v.localSourcePath.trim() }
        : { mode: 'local', defaultBranch }
  }
}

export const versionText = (text: string) => normalizeVersion(text) ?? text.trim()

/**
 * FR-88: the optional `deployment` of "No stack (general)" (Vercel with an own connection and a new or existing project).
 * A composed stack's hosts are set up after create instead (§7, `applyHostSetups`).
 */
export function toDeploymentRequest(v: WizardValues): Schemas['CreateProjectDeploymentRequest'] | null {
  if (v.stackKind !== 'general' || v.deploymentMode !== 'vercel') {
    return null
  }
  return {
    provider: 'vercel',
    connectionId: v.vercelConnectionId,
    ...(v.vercelProjectMode === 'create'
      ? { create: { name: v.vercelProjectName.trim(), rootDirectory: v.vercelRootDirectory.trim() || '.' } }
      : { vercelProjectId: v.vercelProjectId.trim() }),
  }
}

/**
 * FR-5, FR-66, FR-73: scratch sends `initialVersion`; import sends `import`, and `idea` is the version's request.
 * FR-114: `stack` for a composition ("No stack (general)" omits it).
 */
export function toRequest(v: WizardValues): Schemas['CreateProjectRequest'] {
  const deployment = toDeploymentRequest(v)
  const llm = toLlmRequest(v)
  const picks = parsePicks(v.sourceImports)
  const base = {
    ...(v.stackKind === 'compose' ? { stack: toWizardStackRequest(v) } : {}),
    // FR-178: the Stack Analyst infers the stack; no stack and no host setup are sent.
    ...(v.stackKind === 'infer' ? { stackSource: 'infer' as const } : {}),
    name: v.name.trim(),
    idea: v.idea.trim(),
    approvalMode: v.approvalMode,
    complianceThreshold: Number(v.complianceThreshold),
    maxFilesPerStep: Number(v.maxFilesPerStep),
    maxReviewCycles: Number(v.maxReviewCycles),
    maxBuildFixAttempts: Number(v.maxBuildFixAttempts),
    tokenBudget: toBudget(v.tokenBudget),
    git: toGitRequest(v),
    // FR-88: `deployment` only when Vercel is chosen without a stack (skipping omits it).
    ...(deployment ? { deployment } : {}),
    // FR-159: the AI model section.
    ...(llm ? { llm } : {}),
    // FR-171: queued right after creation; a failed import never blocks it.
    ...(picks.length > 0 ? { sourceImports: picks.map(toSourceImportRequest) } : {}),
  }
  return v.source === 'import'
    ? {
        ...base,
        source: 'import',
        import: { releasedTag: releasedTagOf(v), developmentVersion: versionText(v.developmentVersion) },
      }
    : { ...base, source: 'scratch', initialVersion: versionText(v.initialVersion) }
}

/** The released version as the summary says it: "v2.3.0", "release-2.3.0 (2.3.0)" or "Never released". */
export function releasedLabel(v: Pick<WizardValues, 'releasedTag' | 'releasedVersion'>): string {
  const tag = releasedTagOf(v)
  if (tag === null) {
    return 'Never released'
  }
  return v.releasedVersion && normalizeVersion(tag) !== v.releasedVersion ? `${tag} (${v.releasedVersion})` : tag
}

/** `acme` of `acme/todo-app`, or undefined when nothing is picked. */
export function repoOwner(fullName: string): string | undefined {
  const [owner = ''] = fullName.split('/')
  return owner === '' ? undefined : owner
}

export const sourceLabels: Record<Source, string> = {
  scratch: 'Start from scratch',
  import: 'Import an existing repository',
}

/** The wizard's Git options (FR-86). */
export const gitModeOptionLabels: Record<WizardValues['gitMode'], string> = {
  github_app: 'GitHub (Tevrin GitHub App)',
  github_pat: 'Repository URL and access token',
  gitlab: 'GitLab',
  bitbucket: 'Bitbucket',
  local: 'Local repository',
}
/** FR-88, §7: the name suggested for a new target; a database's name stays empty ("the project's name when empty"). */
export function suggestedHostName(projectName: string, slot: HostSlot): string {
  if (slot === 'Group') {
    return (suggestVercelProjectName(projectName) || 'app').slice(0, GROUP_NAME_MAX_LENGTH)
  }
  const suffix = slot === 'Frontend' ? 'web' : slot === 'Backend' ? 'api' : null
  return suffix ? `${suggestVercelProjectName(projectName) || 'app'}-${suffix}`.slice(0, 100) : ''
}
