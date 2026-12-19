import { expect, type APIResponse, type BrowserContext } from '@playwright/test'

/**
 * E2E helpers that talk to the real API through the browser context's request client, so cookies (session and the
 * NFR-SEC `XSRF-TOKEN` pair) are shared with the context's pages. Every test creates its own users and projects.
 */

export const password = 'e2e-password1'

export function uniqueEmail(prefix: string): string {
  return `e2e-${prefix}-${String(Date.now())}-${String(Math.floor(Math.random() * 1e6))}@example.com`
}

export interface TestUser {
  id: string
  email: string
  name: string
}

/**
 * FR-539, D-1.0.0-76: `POST /api/testing/sign-in` through the context's request client, so the `tevrin.auth` and
 * XSRF-TOKEN cookies land in the browser context. It signs in as `email`, creating the account first (with `name` and
 * `password`) when there is none: 201 for a new account, 200 for an existing one. The seam is mapped only in `Testing`, or
 * in Development with `Testing__SignInSeam=true` (the E2E api); the real sign-in through the `auth` pages is M110's spec.
 */
export async function signInViaSeam(
  context: BrowserContext,
  email: string,
  { name, password: accountPassword = password }: { name?: string; password?: string } = {},
): Promise<{ id: string; created: boolean }> {
  const response = await context.request.post('/api/testing/sign-in', { data: { email, name, password: accountPassword } })
  expect([200, 201], `POST /api/testing/sign-in → ${String(response.status())} ${await response.text()}`).toContain(
    response.status(),
  )
  const user = (await response.json()) as { id: string }
  return { id: user.id, created: response.status() === 201 }
}

/**
 * A new account signed in in `context` (the testing seam, FR-539). Use it wherever registration itself isn't under test;
 * registration now happens on the `auth` host (M110's spec covers it).
 */
export async function registerViaApi(context: BrowserContext, prefix: string, name = `E2E ${prefix}`): Promise<TestUser> {
  const email = uniqueEmail(prefix)
  const { id, created } = await signInViaSeam(context, email, { name })
  expect(created, `${email} is a new account`).toBe(true)
  return { id, email, name }
}

async function xsrfHeader(context: BrowserContext): Promise<Record<string, string>> {
  const cookie = (await context.cookies()).find((c) => c.name === 'XSRF-TOKEN')
  if (!cookie) {
    await context.request.get('/api/auth/antiforgery')
    return xsrfHeader(context)
  }
  return { 'X-XSRF-TOKEN': decodeURIComponent(cookie.value) }
}

/** A JSON API call as the context's user (antiforgery header added for mutations). */
export async function api(
  context: BrowserContext,
  method: 'GET' | 'POST' | 'PATCH' | 'PUT' | 'DELETE',
  path: string,
  data?: unknown,
): Promise<APIResponse> {
  const headers = method === 'GET' ? {} : await xsrfHeader(context)
  return context.request.fetch(path, { method, headers, data: data ?? (method === 'GET' ? undefined : {}) })
}

export async function apiJson<T>(context: BrowserContext, method: Parameters<typeof api>[1], path: string, data?: unknown) {
  const response = await api(context, method, path, data)
  expect(response.ok(), `${method} ${path} → ${String(response.status())} ${await response.text()}`).toBe(true)
  return (await response.json()) as T
}

export type ApprovalMode = 'strict' | 'advisory' | 'autonomous'

export interface ProjectRef {
  id: string
  name: string
}

/** POST /api/projects with the Local Git provider (no keys configured → the Fake LLM provider). */
export async function createProjectViaApi(
  context: BrowserContext,
  name: string,
  approvalMode: ApprovalMode = 'strict',
): Promise<ProjectRef> {
  const project = await apiJson<{ id: string; name: string }>(context, 'POST', '/api/projects', {
    name,
    idea: `${name}: an API that lets small teams track their work items.`,
    approvalMode,
    complianceThreshold: 0.9,
    maxFilesPerStep: 20,
    maxReviewCycles: 3,
    tokenBudget: null,
    git: { provider: 'local', repoUrl: null, defaultBranch: 'main', token: null },
  })
  return { id: project.id, name: project.name }
}

export async function addMember(context: BrowserContext, projectId: string, email: string, role: 'owner' | 'contributor' | 'viewer') {
  await apiJson(context, 'POST', `/api/projects/${projectId}/members`, { email, role })
}

interface ArtifactDto {
  id: string
  version: number
  status: string
}

/** Polls `GET …/artifacts/:type/latest` until the latest version is a draft (agent output arrives via a background job). */
export async function waitForDraft(context: BrowserContext, projectId: string, type: string, timeout = 60_000) {
  let draft: ArtifactDto | null = null
  await expect
    .poll(
      async () => {
        const response = await api(context, 'GET', `/api/projects/${projectId}/artifacts/${type}/latest`)
        if (!response.ok()) {
          return 'none'
        }
        const a = (await response.json()) as ArtifactDto
        draft = a.status === 'draft' ? a : null
        return a.status
      },
      { timeout, intervals: [250, 500, 1000] },
    )
    .toBe('draft')
  return draft as unknown as ArtifactDto
}

export interface Gate {
  id: string
  runId: string
  type: string
  status: string
}

interface PipelineRunRef {
  id: string
  subjectId?: string | null
}

/** FR-612: a Build project's runs, one per release version (`subjectId`), newest first. */
async function buildRuns(context: BrowserContext, projectId: string): Promise<PipelineRunRef[]> {
  const runs = await apiJson<PipelineRunRef[]>(context, 'GET', `/api/projects/${projectId}/pipeline-runs`)
  return runs.filter((r) => r.subjectId != null)
}

/** FR-611: every gate of a Build project (the gates of each release version's run), newest first. */
export async function buildGates<T extends { id: string; createdAt?: string } = Gate>(
  context: BrowserContext,
  projectId: string,
): Promise<T[]> {
  const runs = await buildRuns(context, projectId)
  const lists = await Promise.all(runs.map((r) => apiJson<T[]>(context, 'GET', `/api/pipeline-runs/${r.id}/gates`)))
  const byId = new Map<string, T>()
  for (const g of lists.flat()) {
    byId.set(g.id, g)
  }
  return [...byId.values()].sort((a, b) => (b.createdAt ?? '').localeCompare(a.createdAt ?? ''))
}

/** FR-611: the one gate decision route, through the gate's run. */
export const gateDecisionPath = (gate: Pick<Gate, 'id' | 'runId'>, action: 'approve' | 'reject' = 'approve') =>
  `/api/pipeline-runs/${gate.runId}/gates/${gate.id}/${action}`

/**
 * FR-612: a page of the agent runs of a Build project's current release version (the run whose `subjectId` is the
 * project's `releaseVersionId`); `query` is the agent-runs query (`limit=…&agent=…`).
 */
/** FR-612: the fields of an agent run (`PipelineAgentRunDto`) the specs read. */
export interface AgentRunRow {
  id: string
  agent: string
  stageId: string
  status: string
  toolCallCount: number
  inputArtifacts: { key: string; version: number }[]
  agentKey: string | null
  legacyAgentKey: string | null
  presetId: string | null
  presetVersion: string | null
}

export async function buildAgentRuns(context: BrowserContext, projectId: string, query = ''): Promise<{ items: AgentRunRow[] }> {
  const project = await apiJson<{ releaseVersionId: string | null }>(context, 'GET', `/api/projects/${projectId}`)
  const runs = await buildRuns(context, projectId)
  const run = runs.find((r) => r.subjectId === project.releaseVersionId) ?? runs[0]
  if (!run) {
    return { items: [] }
  }
  return apiJson<{ items: AgentRunRow[] }>(context, 'GET', `/api/pipeline-runs/${run.id}/agent-runs${query ? `?${query}` : ''}`)
}

export async function waitForPendingGate(context: BrowserContext, projectId: string, type: string, timeout = 60_000) {
  let gate: Gate | undefined
  await expect
    .poll(
      async () => {
        const gates = await buildGates(context, projectId)
        gate = gates.find((g) => g.status === 'pending' && g.type === type)
        return gate !== undefined
      },
      { timeout, intervals: [250, 500, 1000] },
    )
    .toBe(true)
  return gate as unknown as Gate
}

interface ProjectStateDto {
  phase: string
  status: string
  checkpoint: number
  executionStatus: string
  review: { cycle: number; latestDecision: string | null; status: string }
}

export async function projectState(context: BrowserContext, projectId: string) {
  return apiJson<ProjectStateDto>(context, 'GET', `/api/projects/${projectId}/state`)
}

/**
 * Drives a Fake + Local project through the API (no UI) up to `target`. Used to give a11y and permission specs real
 * content; the full UI journey lives in lifecycle.spec.ts. Assumes strict mode (spec, plan and pre-release gates).
 */
export async function driveProject(
  context: BrowserContext,
  projectId: string,
  target: 'specification' | 'planning' | 'execution' | 'review' | 'released',
) {
  const approveDraft = async (type: string) => {
    const draft = await waitForDraft(context, projectId, type)
    await apiJson(context, 'POST', `/api/projects/${projectId}/artifacts/${draft.id}/approve`, {})
  }
  const approveGate = async (type: string) => {
    const gate = await waitForPendingGate(context, projectId, type)
    await apiJson(context, 'POST', gateDecisionPath(gate), {})
  }

  await apiJson(context, 'POST', `/api/projects/${projectId}/refinement/run`, { answers: [] })
  await approveDraft('project_request')
  await apiJson(context, 'POST', `/api/projects/${projectId}/phase/advance`, {})
  if (target === 'specification') {
    await waitForDraft(context, projectId, 'technical_specification')
    return
  }
  await approveDraft('technical_specification')
  await apiJson(context, 'POST', `/api/projects/${projectId}/phase/advance`, {})
  await approveGate('spec_approval')
  if (target === 'planning') {
    await waitForDraft(context, projectId, 'implementation_plan')
    return
  }
  await approveDraft('implementation_plan')
  await apiJson(context, 'POST', `/api/projects/${projectId}/phase/advance`, {})
  await approveGate('plan_approval')
  if (target === 'execution') {
    return
  }
  await apiJson(context, 'POST', `/api/projects/${projectId}/execution/start`)
  await expect
    .poll(async () => (await projectState(context, projectId)).phase, { timeout: 120_000, intervals: [500, 1000] })
    .toBe('review')
  // Fake review: cycle 1 → review_required with a one-step optimisation plan, cycle 2 → release_eligible.
  await expect
    .poll(async () => (await projectState(context, projectId)).review.latestDecision, { timeout: 120_000 })
    .not.toBeNull()
  if ((await projectState(context, projectId)).review.latestDecision === 'review_required') {
    await approveDraft('optimization_plan')
  }
  if (target === 'review') {
    await waitForPendingGate(context, projectId, 'pre_release', 180_000)
    return
  }
  await approveGate('pre_release')
  await expect
    .poll(async () => (await projectState(context, projectId)).status, { timeout: 120_000, intervals: [500, 1000] })
    .toBe('released')
}
