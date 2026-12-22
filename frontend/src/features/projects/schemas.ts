import { IDEA_REQUIRED_WITH_ITEMS, parsePicks } from '../trackers/tracker-picks'
import { z } from 'zod'

import { checkNewVersion, DEFAULT_INITIAL_VERSION, normalizeVersion } from '../versions/semver'
import { agentKeys, agentLabels, approvalModes } from './labels'
import { llmProviderValues } from './llm-provider-labels'
import { hostFieldDefaults, hostFieldNames, type HostFieldName } from './wizard-host-fields'
import { hostChecks } from './wizard-hosts'

/**
 * Client-side validation mirroring the API's limits (backend ProjectLimits / ProjectDefaults). Numeric inputs are
 * kept as strings in the forms and converted when the request is built; the API re-validates everything.
 */
export const limits = {
  nameMax: 100,
  ideaMax: 10_000,
  thresholdMin: 0.5,
  thresholdMax: 1,
  filesMin: 1,
  filesMax: 100,
  cyclesMin: 1,
  cyclesMax: 10,
  /** FR-258: build-fix attempts per review cycle (0 turns the build check off). */
  buildFixMin: 0,
  buildFixMax: 10,
  /** FR-631: tool calls an execution agent may make in one conversation. */
  stepToolCallsMin: 40,
  stepToolCallsMax: 200,
  /** FR-636: execution steps that may run at the same time. */
  parallelStepsMin: 1,
  parallelStepsMax: 3,
  budgetMin: 1000,
  urlMax: 2048,
  branchMax: 255,
  secretMax: 1024,
  modelMax: 200,
  emailMax: 256,
} as const

/** FR-5 defaults. */
export const projectDefaults = {
  approvalMode: 'advisory',
  complianceThreshold: '0.90',
  maxFilesPerStep: '20',
  maxReviewCycles: '3',
  maxBuildFixAttempts: '5',
  defaultBranch: 'main',
} as const

/** `https://github.com/OWNER/REPO`, optionally ending in `.git` (FR-35). */
export const GITHUB_REPO_URL = /^https:\/\/github\.com\/[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\/[A-Za-z0-9._-]+$/

type Check = string | null

export function checkName(v: string): Check {
  const t = v.trim()
  if (!t) {
    return 'Enter a project name.'
  }
  return t.length > limits.nameMax ? `Project names are at most ${String(limits.nameMax)} characters.` : null
}

export function checkThreshold(v: string): Check {
  const n = Number(v)
  const ok =
    v.trim() !== '' &&
    Number.isFinite(n) &&
    n >= limits.thresholdMin &&
    n <= limits.thresholdMax &&
    /^\d+(\.\d{1,2})?$/.test(v.trim())
  return ok ? null : 'Enter a compliance threshold from 0.50 to 1.00 (two decimal places at most).'
}

function checkWholeNumber(v: string, min: number, max: number, label: string): Check {
  const n = Number(v)
  const ok = /^\d+$/.test(v.trim()) && n >= min && n <= max
  return ok ? null : `Enter a whole number from ${String(min)} to ${String(max)} for ${label}.`
}

export const checkMaxFiles = (v: string) =>
  checkWholeNumber(v, limits.filesMin, limits.filesMax, 'max files per step')

export const checkMaxCycles = (v: string) =>
  checkWholeNumber(v, limits.cyclesMin, limits.cyclesMax, 'max review cycles')

/** FR-258 (SPEC §7 part 2): the help text of the "Build fix attempts" field. */
export const BUILD_FIX_HINT = 'Fix attempts per cycle before review. 0 turns the build check off'

/** FR-258: 0–10 build-fix attempts per review cycle. */
export const checkMaxBuildFixAttempts = (v: string) =>
  checkWholeNumber(v, limits.buildFixMin, limits.buildFixMax, 'build fix attempts')

/** FR-631: 40–200 tool calls per conversation of a step. */
export const checkMaxStepToolCalls = (v: string) =>
  checkWholeNumber(v, limits.stepToolCallsMin, limits.stepToolCallsMax, 'tool calls per step')

/** FR-636: 1–3 steps at the same time. */
export const checkMaxParallelSteps = (v: string) =>
  checkWholeNumber(v, limits.parallelStepsMin, limits.parallelStepsMax, 'steps at the same time')

/** Empty means unlimited. */
export function checkTokenBudget(v: string): Check {
  if (v.trim() === '') {
    return null
  }
  const ok = /^\d+$/.test(v.trim()) && Number(v) >= limits.budgetMin && Number.isSafeInteger(Number(v))
  return ok ? null : `Enter a whole number of at least ${limits.budgetMin.toLocaleString()} tokens, or leave it empty for no limit.`
}

export function checkBranch(v: string): Check {
  const t = v.trim()
  if (!t) {
    return 'Enter the default branch, such as "main".'
  }
  return t.length > limits.branchMax ? `Branch names are at most ${String(limits.branchMax)} characters.` : null
}

export function checkRepoUrl(v: string): Check {
  const t = v.trim()
  if (!t) {
    return 'Enter the GitHub repository URL.'
  }
  return GITHUB_REPO_URL.test(t) && t.length <= limits.urlMax
    ? null
    : 'Enter a URL like https://github.com/owner/repo.'
}

export function checkSecret(v: string, label: string): Check {
  return v.length > limits.secretMax ? `The ${label} is at most ${String(limits.secretMax)} characters.` : null
}

/** Parses an optional budget input into the request value (`null` = unlimited). */
export const toBudget = (v: string): number | null => (v.trim() === '' ? null : Number(v))

/** FR-66: the initial version is semver (a leading `v` is stripped). */
export function checkInitialVersion(v: string): Check {
  const check = checkNewVersion(v, null)
  return check.ok ? null : check.message
}

const str = z.string()

/** Adds `message` at `path` when the check fails. */
function addCheck(ctx: z.RefinementCtx, path: string, message: Check) {
  if (message) {
    ctx.addIssue({ code: 'custom', path: [path], message })
  }
}

// ---- New-project wizard (FR-5) ---------------------------------------------------------------------------------

/** FR-73: the released-version radio value for "Never released" (sent as `releasedTag: null`). */
export const NEVER_RELEASED = '__never_released__'

/** FR-73: the released tag the wizard sends, or `null` for "Never released" (the radio option or an empty field). */
export function releasedTagOf(v: Pick<WizardValues, 'releasedTag'>): string | null {
  const tag = v.releasedTag.trim()
  return tag === '' || tag === NEVER_RELEASED ? null : tag
}

export const localSourcePathMax = 1024

/** FR-159: the wizard's per-agent model fields (flat, so the error summary and field ids stay one level). */
export const wizardAgentModelFields = {
  ideaRefinement: 'llmModelIdeaRefinement',
  specGenerator: 'llmModelSpecGenerator',
  planGenerator: 'llmModelPlanGenerator',
  codeGenerator: 'llmModelCodeGenerator',
  codeReview: 'llmModelCodeReview',
  stackAnalyst: 'llmModelStackAnalyst',
  stackAdvisor: 'llmModelStackAdvisor',
} as const satisfies Record<(typeof agentKeys)[number], string>

/** FR-607: the wizard's per-agent provider fields ('' = Use project default). */
export const wizardAgentProviderFields = {
  ideaRefinement: 'llmAgentProviderIdeaRefinement',
  specGenerator: 'llmAgentProviderSpecGenerator',
  planGenerator: 'llmAgentProviderPlanGenerator',
  codeGenerator: 'llmAgentProviderCodeGenerator',
  codeReview: 'llmAgentProviderCodeReview',
  stackAnalyst: 'llmAgentProviderStackAnalyst',
  stackAdvisor: 'llmAgentProviderStackAdvisor',
} as const satisfies Record<(typeof agentKeys)[number], string>

/** FR-607: the agents' keys on the wire (`CreateProjectLlmRequest.agents`). */
export const wizardAgentWireKeys = {
  ideaRefinement: 'idea_refinement',
  specGenerator: 'spec_generator',
  planGenerator: 'plan_generator',
  codeGenerator: 'code_generator',
  codeReview: 'code_review',
  stackAnalyst: 'stack_analyst',
  stackAdvisor: 'stack_advisor',
} as const satisfies Record<(typeof agentKeys)[number], string>

const modelTooLong = `Model ids are at most ${String(limits.modelMax)} characters.`

/** The wizard's fields, without the cross-field refinement (also used to check a restored session-storage draft). */
export const wizardShape = z.object({
  /** FR-73: start from scratch, or import an existing repository. */
  source: z.enum(['scratch', 'import']),
  name: str,
  idea: str,
  /** FR-171: the tracker items to import, as JSON (tracker-picks.ts): kept in the FR-159 draft, sent as `sourceImports[]`. */
  sourceImports: str,
  approvalMode: z.enum(approvalModes),
  complianceThreshold: str,
  maxFilesPerStep: str,
  maxReviewCycles: str,
  maxBuildFixAttempts: str,
  tokenBudget: str,
  /**
   * FR-82, FR-86, FR-132, FR-135: `github_app` (picker / create), `github_pat` (URL + token), `gitlab` (picker / create),
   * `bitbucket` (picker / create) or `local`.
   */
  gitMode: z.enum(['github_app', 'github_pat', 'gitlab', 'bitbucket', 'local']),
  repoUrl: str,
  defaultBranch: str,
  gitToken: str,
  /**
   * `github_app`: the picked repository (`owner/name`) and the installation that grants it (a number, as text).
   * `gitlab`: the picked project's full path (`group/sub/project`). `bitbucket`: the repository's `workspace/slug`.
   */
  repoFullName: str,
  installationId: str,
  /**
   * FR-132, FR-136 `gitlab`: the caller's GitLab connection (bound to the project), its instance, and the picked
   * project's GitLab id.
   */
  gitlabConnectionId: str,
  gitlabInstanceId: str,
  gitlabRepoId: str,
  /** FR-135 `bitbucket`: the caller's Bitbucket connection, and the picked repository's Bitbucket UUID. */
  bitbucketConnectionId: str,
  bitbucketRepoId: str,
  /** `github_app`: the picked repository already has commits (FR-86 warning). */
  repoHasCode: z.boolean(),
  initialVersion: str,
  /** FR-73 import: the released tag (a tag name, NEVER_RELEASED, or '' typed as "never released"). */
  releasedTag: str,
  /** FR-73 import: the released tag's semver ('' when never released or not a version), kept in sync by the wizard. */
  releasedVersion: str,
  /** FR-73 import: the version to develop. */
  developmentVersion: str,
  /** FR-73 import with `local` (development only): the server path of the repository to import. */
  localSourcePath: str,
  /**
   * FR-114, FR-641 Stack step: `recommend` (a repository without code: the Stack Advisor recommends the stack after create)
   * or a composition from the five sub-steps (FR-129: presets are retired).
   * The composition is one option id per choice ('' = not chosen yet) and the layer paths (FR-119). FR-178: `infer`
   * (a repository with code) infers it. Both leave the stack and hosts to the Analysis page.
   */
  stackKind: z.enum(['recommend', 'compose', 'infer']),
  stackFrontend: str,
  stackBackend: str,
  stackData: str,
  stackVcs: str,
  stackFrontendHost: str,
  stackBackendHost: str,
  stackDatabaseHost: str,
  stackLocal: str,
  stackOriginModel: str,
  stackFrontendPath: str,
  stackBackendPath: str,
  /** FR-118: the identity of the import detection last applied to the stack fields ('' = none). */
  stackDetection: str,
  /** §7 Deployment step of a composed stack: one set of flat fields per target and database (wizard-host-fields). */
  ...(Object.fromEntries(hostFieldNames.map((name) => [name, str])) as Record<HostFieldName, typeof str>),
  /** §4.28: the composition's `deploy.separateParts` (`database,frontend`). */
  stackSeparateParts: str,
  /** FR-188: the last `windows[]` of `POST /api/stack/options` (JSON), which decide the step's windows (D-V4-19). */
  hostWindows: str,
  /** R10: the origin model a split invalidated and the server's reason; asked again when the parts change. */
  hostClearedOrigin: str,
  hostOriginNote: str,
  /** FR-159 AI model section: '' until a usable provider is chosen (an unusable one is never preselected). */
  llmProvider: z.enum([...llmProviderValues, '']),
  /** One of the caller's own connections for the provider, or '' (system key, keyless, or none shown). */
  llmCredentialId: str,
  llmDefaultModel: str,
  llmModelIdeaRefinement: str,
  llmModelSpecGenerator: str,
  llmModelPlanGenerator: str,
  llmModelCodeGenerator: str,
  llmModelCodeReview: str,
  llmModelStackAnalyst: str,
  llmModelStackAdvisor: str,
  llmAgentProviderIdeaRefinement: z.enum([...llmProviderValues, '']),
  llmAgentProviderSpecGenerator: z.enum([...llmProviderValues, '']),
  llmAgentProviderPlanGenerator: z.enum([...llmProviderValues, '']),
  llmAgentProviderCodeGenerator: z.enum([...llmProviderValues, '']),
  llmAgentProviderCodeReview: z.enum([...llmProviderValues, '']),
  llmAgentProviderStackAnalyst: z.enum([...llmProviderValues, '']),
  llmAgentProviderStackAdvisor: z.enum([...llmProviderValues, '']),
})

/** One loose object plus one refinement, so every field is checked together (per-step checks use RHF `trigger`). */
export const wizardSchema = wizardShape.superRefine((v, ctx) => {
  const importing = v.source === 'import'
  addCheck(ctx, 'name', checkName(v.name))
  if (importing) {
    const releasedTag = releasedTagOf(v)
    const released = releasedTag === null ? null : v.releasedVersion || normalizeVersion(releasedTag)
    if (releasedTag !== null && !released) {
      addCheck(
        ctx,
        'releasedTag',
        "This tag isn't a semantic version (for example v2.3.0). Enter the released version's tag, or leave it empty.",
      )
    }
    const check = checkNewVersion(v.developmentVersion, released)
    addCheck(ctx, 'developmentVersion', check.ok ? null : check.message)
    if (v.gitMode === 'local') {
      const path = v.localSourcePath.trim()
      addCheck(
        ctx,
        'localSourcePath',
        !path
          ? 'Enter the path of the repository to import.'
          : path.length > localSourcePathMax
            ? `The path is at most ${String(localSourcePathMax)} characters.`
            : null,
      )
    }
  } else {
    addCheck(ctx, 'initialVersion', checkInitialVersion(v.initialVersion))
  }
  addCheck(
    ctx,
    'idea',
    !v.idea.trim()
      ? parsePicks(v.sourceImports).length > 0
        ? IDEA_REQUIRED_WITH_ITEMS
        : importing
          ? 'Describe what this version should deliver.'
          : 'Describe your idea: what should the software do, and for whom?'
      : v.idea.length > limits.ideaMax
        ? `The ${importing ? 'request' : 'idea'} is at most ${limits.ideaMax.toLocaleString()} characters.`
        : null,
  )
  addCheck(ctx, 'complianceThreshold', checkThreshold(v.complianceThreshold))
  addCheck(ctx, 'maxFilesPerStep', checkMaxFiles(v.maxFilesPerStep))
  addCheck(ctx, 'maxReviewCycles', checkMaxCycles(v.maxReviewCycles))
  addCheck(ctx, 'maxBuildFixAttempts', checkMaxBuildFixAttempts(v.maxBuildFixAttempts))
  addCheck(ctx, 'tokenBudget', checkTokenBudget(v.tokenBudget))
  addCheck(ctx, 'defaultBranch', checkBranch(v.defaultBranch))
  if (v.gitMode === 'github_pat') {
    addCheck(ctx, 'repoUrl', checkRepoUrl(v.repoUrl))
    addCheck(ctx, 'gitToken', checkSecret(v.gitToken, 'access token'))
  }
  if (v.gitMode === 'github_app' && (!v.repoFullName || !v.installationId)) {
    addCheck(ctx, 'repoFullName', 'Pick a repository, or create one.')
  }
  if (v.gitMode === 'gitlab') {
    addCheck(ctx, 'gitlabConnectionId', v.gitlabConnectionId ? null : 'Connect GitLab, or choose another option.')
    addCheck(
      ctx,
      'repoFullName',
      v.gitlabConnectionId && (!v.repoFullName || !v.gitlabRepoId)
        ? importing
          ? 'Pick the GitLab project to import.'
          : 'Pick a GitLab project, or create one.'
        : null,
    )
  }
  if (v.gitMode === 'bitbucket') {
    addCheck(ctx, 'bitbucketConnectionId', v.bitbucketConnectionId ? null : 'Connect Bitbucket, or choose another option.')
    addCheck(
      ctx,
      'repoFullName',
      v.bitbucketConnectionId && (!v.repoFullName || !v.bitbucketRepoId)
        ? importing
          ? 'Pick the Bitbucket repository to import.'
          : 'Pick a Bitbucket repository, or create one.'
        : null,
    )
  }
  // FR-114: a composition needs a choice (or None) for each layer up to VCS; compatibility is the server's (D-V4-19).
  if (v.stackKind === 'compose') {
    addCheck(ctx, 'stackFrontend', v.stackFrontend ? null : 'Choose the frontend, or None.')
    addCheck(ctx, 'stackBackend', v.stackBackend ? null : 'Choose the backend, or None.')
    addCheck(ctx, 'stackData', v.stackData ? null : 'Choose the data layer, or None.')
    addCheck(ctx, 'stackVcs', v.stackVcs ? null : 'Choose the version control host.')
  }
  // §7: the hosts chosen in the Deployment step of a composed stack.
  for (const [field, message] of hostChecks(v)) {
    addCheck(ctx, field, message)
  }
  // FR-159: the AI model section.
  addCheck(ctx, 'llmProvider', v.llmProvider ? null : 'Choose an AI provider you can use, or add a connection for one.')
  const model = v.llmDefaultModel.trim()
  addCheck(ctx, 'llmDefaultModel', !model ? 'Choose the default model, or enter its id.' : model.length > limits.modelMax ? modelTooLong : null)
  // FR-607: an agent given a provider of its own needs a model of that provider.
  for (const agent of agentKeys) {
    const field = wizardAgentModelFields[agent]
    const agentModel = v[field].trim()
    const own = v[wizardAgentProviderFields[agent]] !== ''
    addCheck(
      ctx,
      field,
      own && !agentModel ? `Choose a model for ${agentLabels[agent]}.` : own && agentModel.length > limits.modelMax ? modelTooLong : null,
    )
  }
})

export type WizardValues = z.infer<typeof wizardSchema>

export const wizardDefaults: WizardValues = {
  source: 'scratch',
  name: '',
  idea: '',
  sourceImports: '[]',
  approvalMode: projectDefaults.approvalMode,
  complianceThreshold: projectDefaults.complianceThreshold,
  maxFilesPerStep: projectDefaults.maxFilesPerStep,
  maxReviewCycles: projectDefaults.maxReviewCycles,
  maxBuildFixAttempts: projectDefaults.maxBuildFixAttempts,
  tokenBudget: '',
  gitMode: 'github_pat',
  repoUrl: '',
  defaultBranch: projectDefaults.defaultBranch,
  gitToken: '',
  repoFullName: '',
  installationId: '',
  gitlabConnectionId: '',
  gitlabInstanceId: '',
  gitlabRepoId: '',
  bitbucketConnectionId: '',
  bitbucketRepoId: '',
  repoHasCode: false,
  initialVersion: DEFAULT_INITIAL_VERSION,
  releasedTag: '',
  releasedVersion: '',
  developmentVersion: DEFAULT_INITIAL_VERSION,
  localSourcePath: '',
  stackKind: 'recommend',
  stackFrontend: '',
  stackBackend: '',
  stackData: '',
  stackVcs: '',
  stackFrontendHost: '',
  stackBackendHost: '',
  stackDatabaseHost: '',
  stackLocal: '',
  stackOriginModel: '',
  stackFrontendPath: 'frontend',
  stackBackendPath: 'backend',
  stackDetection: '',
  ...hostFieldDefaults,
  stackSeparateParts: '',
  hostWindows: '',
  hostClearedOrigin: '',
  hostOriginNote: '',
  llmProvider: '',
  llmCredentialId: '',
  llmDefaultModel: '',
  llmModelIdeaRefinement: '',
  llmModelSpecGenerator: '',
  llmModelPlanGenerator: '',
  llmModelCodeGenerator: '',
  llmModelCodeReview: '',
  llmModelStackAnalyst: '',
  llmModelStackAdvisor: '',
  llmAgentProviderIdeaRefinement: '',
  llmAgentProviderSpecGenerator: '',
  llmAgentProviderPlanGenerator: '',
  llmAgentProviderCodeGenerator: '',
  llmAgentProviderCodeReview: '',
  llmAgentProviderStackAnalyst: '',
  llmAgentProviderStackAdvisor: '',
}

// ---- Settings → General (FR-7) ---------------------------------------------------------------------------------

export const generalSchema = z
  .object({
    name: str,
    approvalMode: z.enum(approvalModes),
    complianceThreshold: str,
    maxFilesPerStep: str,
    maxReviewCycles: str,
    maxBuildFixAttempts: str,
    tokenBudget: str,
  })
  .superRefine((v, ctx) => {
    addCheck(ctx, 'name', checkName(v.name))
    addCheck(ctx, 'complianceThreshold', checkThreshold(v.complianceThreshold))
    addCheck(ctx, 'maxFilesPerStep', checkMaxFiles(v.maxFilesPerStep))
    addCheck(ctx, 'maxReviewCycles', checkMaxCycles(v.maxReviewCycles))
    addCheck(ctx, 'maxBuildFixAttempts', checkMaxBuildFixAttempts(v.maxBuildFixAttempts))
    addCheck(ctx, 'tokenBudget', checkTokenBudget(v.tokenBudget))
  })

export type GeneralValues = z.infer<typeof generalSchema>

// ---- Settings → Execution (FR-631, FR-636) ---------------------------------------------------------------------

/** FR-631, FR-636: the API's defaults, for a project read that leaves the fields out. */
export const DEFAULT_STEP_TOOL_CALLS = 80
export const DEFAULT_PARALLEL_STEPS = 1

export const executionSettingsSchema = z.object({ maxStepToolCalls: str, maxParallelSteps: str }).superRefine((v, ctx) => {
  addCheck(ctx, 'maxStepToolCalls', checkMaxStepToolCalls(v.maxStepToolCalls))
  addCheck(ctx, 'maxParallelSteps', checkMaxParallelSteps(v.maxParallelSteps))
})

export type ExecutionSettingsValues = z.infer<typeof executionSettingsSchema>
