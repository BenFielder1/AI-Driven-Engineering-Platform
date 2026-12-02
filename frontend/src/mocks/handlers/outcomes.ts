import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { currentUser, nextId, unauthenticated } from './auth'
import { allDefinitions } from './engine-run-control'
import { pipelinesDb, seedPipelineRun, type StoredPipelineRun } from './pipeline-store'
import { problem } from './problem'
import { access, type StoredProject } from './projects'

type Definition = Schemas['PipelineDefinitionDto']
type Score = Schemas['OutcomeScoreDto']

const next = (to: string) => ({ kind: 'next' as const, to, on: null, title: null, maxIterations: null, maxIterationsSetting: null })

/**
 * FR-373's `fixture-outcomes` as a definition DTO (a test pipeline): `assess` writes `assessment` with an
 * `interviewProbability`; `interview` is a Brier outcome predicted from it, `offers` a plain number.
 */
export const outcomesFixtureDefinition: Definition = {
  pipelineId: 'fixture-outcomes',
  title: 'Fixture outcomes',
  version: 1,
  hash: 'b0b1b2b3b4b5b6b7b8b9babbbcbdbebfc0c1c2c3c4c5c6c7c8c9cacbcccdcecf',
  packId: 'fixtures',
  start: ['assess'],
  stages: [
    { id: 'assess', title: 'Assess', kind: 'agent', status: 'assessing', agentKey: 'assessor', inputs: [], output: 'assessment', gate: null, transitions: [next('wrap')] },
    { id: 'wrap', title: 'Wrap up', kind: 'manual', status: 'wrapping', agentKey: null, inputs: ['assessment'], output: null, gate: null, transitions: [] },
  ],
  artifacts: [{ key: 'assessment', title: 'Assessment', format: 'json', scope: 'run' }],
  statuses: [
    { name: 'assessing', generic: 'active' },
    { name: 'wrapping', generic: 'active' },
    { name: 'done', generic: 'completed' },
  ],
  runControl: 'engine',
  approvalModes: [],
  defaultApprovalMode: null,
  triggers: [{ kind: 'manual', input: null }],
  outcomes: [
    {
      metric: 'interview',
      title: 'Got an interview',
      kind: 'probability_brier',
      target: { stage: 'assess' },
      prediction: { artifact: 'assessment', path: 'interviewProbability' },
    },
    { metric: 'offers', title: 'Offers received', kind: 'number', target: { stage: 'assess' }, prediction: null },
  ],
}

/**
 * A `fixture-outcomes` run. `assessed` (default true): `assess` completed with `interviewProbability` 0.7; false: the run
 * is still at `assess`, so recording gives 409 OUTCOME_TARGET_MISSING.
 */
export function seedOutcomesRun(
  project: StoredProject,
  { assessed = true, status = 'active' }: { assessed?: boolean; status?: Schemas['PipelineRunDto']['status'] } = {},
): StoredPipelineRun {
  return seedPipelineRun(project, {
    definition: outcomesFixtureDefinition,
    current: assessed ? 'wrap' : 'assess',
    packStatus: assessed ? 'wrapping' : 'assessing',
    status,
    completedStages: assessed ? ['assess'] : [],
    timeline: assessed ? [{ kind: 'stage_entered', stageId: 'assess', iteration: 1, checkpoint: 1 }] : [],
    artifacts: assessed ? [{ key: 'assessment', versions: [{ status: 'locked', content: '{"interviewProbability":0.7}' }] }] : [],
  })
}

/** FR-396: the fan-out branches of `fixture-forecast-outcomes`'s `forecast` stage. */
export const forecastBranches = ['alpha', 'beta', 'gamma'] as const

/**
 * FR-396's fan-out target as a definition DTO (a test pipeline): `forecast` fans out to three forecasters, each writing a
 * `forecast` version with a `probability`; `hit` is a Brier outcome scored once per branch (§4.86).
 */
export const forecastOutcomesFixtureDefinition: Definition = {
  ...outcomesFixtureDefinition,
  pipelineId: 'fixture-forecast-outcomes',
  title: 'Fixture forecast outcomes',
  hash: 'f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff000102030405060708090a0b0c0d0e0f',
  start: ['forecast'],
  stages: [
    {
      id: 'forecast',
      title: 'Forecast',
      kind: 'agent',
      status: 'forecasting',
      agentKey: null,
      inputs: [],
      output: 'forecast',
      gate: null,
      transitions: [next('wrap')],
      fanOut: { agents: [...forecastBranches], count: null },
    },
    { id: 'wrap', title: 'Wrap up', kind: 'manual', status: 'wrapping', agentKey: null, inputs: ['forecast'], output: null, gate: null, transitions: [] },
  ],
  artifacts: [{ key: 'forecast', title: 'Forecast', format: 'json', scope: 'run' }],
  statuses: [
    { name: 'forecasting', generic: 'active' },
    { name: 'wrapping', generic: 'active' },
    { name: 'done', generic: 'completed' },
  ],
  outcomes: [
    { metric: 'hit', title: 'Market resolved Yes', kind: 'probability_brier', target: { stage: 'forecast' }, prediction: { artifact: 'forecast', path: 'probability' } },
  ],
}

/**
 * A completed-forecast `fixture-forecast-outcomes` run: one `forecast` version per branch, in branch order, with
 * probabilities `predictions` (default 0.6, 0.8 and 0.3, §4.86's example).
 */
export function seedForecastOutcomesRun(project: StoredProject, predictions: readonly number[] = [0.6, 0.8, 0.3]): StoredPipelineRun {
  return seedPipelineRun(project, {
    definition: forecastOutcomesFixtureDefinition,
    current: 'wrap',
    packStatus: 'wrapping',
    status: 'completed',
    completedStages: ['forecast'],
    timeline: [{ kind: 'stage_entered', stageId: 'forecast', iteration: 1, checkpoint: 1 }],
    artifacts: [{ key: 'forecast', versions: predictions.map((p) => ({ status: 'locked' as const, content: JSON.stringify({ probability: p }) })) }],
  })
}

/** Seeds a declared score for a run (as the API stores one). */
export function seedDeclaredOutcome(stored: StoredPipelineRun, score: Partial<Score> & Pick<Score, 'metric' | 'kind' | 'value' | 'score'>): Score {
  const seeded: Score = {
    id: nextId(),
    pipelineRunId: stored.run.id,
    target: { agentRunId: null, artifactKey: null, version: null },
    prediction: null,
    observedAt: '2026-11-25T00:00:00Z',
    source: 'user:seed',
    createdBy: null,
    createdAt: new Date(Date.parse('2026-11-25T09:00:00Z') + pipelinesDb.outcomes.length * 60_000).toISOString(),
    declared: true,
    supersededAt: null,
    note: null,
    ...score,
  }
  pipelinesDb.outcomes.push(seeded)
  return seeded
}

function readPath(content: string, path: string): unknown {
  let value: unknown
  try {
    value = JSON.parse(content)
  } catch {
    return undefined
  }
  for (const part of path.split('.')) {
    value = typeof value === 'object' && value !== null ? (value as Record<string, unknown>)[part] : undefined
  }
  return value
}

/** §4.83, §4.86: recording a metric again supersedes every current score of it in the run (every branch). */
function supersede(runId: string, metric: string, now: string) {
  for (const s of pipelinesDb.outcomes) {
    if (s.pipelineRunId === runId && s.declared === true && s.metric === metric && !s.supersededAt) {
      s.supersededAt = now
    }
  }
}

const runNotFound = () => problem(404, 'NOT_FOUND', 'The pipeline run was not found.')
const targetMissing = () => problem(409, 'OUTCOME_TARGET_MISSING', 'The run has no completed target stage for that outcome.')

/** FR-353, FR-374: list a run's scores (Viewer), and record a declared metric (Contributor) as §4.83 resolves it. */
export const outcomeHandlers = [
  http.get('*/api/pipeline-runs/:runId/outcomes', ({ params }) => {
    if (!currentUser()) {
      return unauthenticated()
    }
    const stored = pipelinesDb.runs.find((r) => r.run.id === params.runId)
    if (!stored || access(stored.run.projectId) instanceof Response) {
      return runNotFound()
    }
    return HttpResponse.json<Score[]>(pipelinesDb.outcomes.filter((s) => s.pipelineRunId === stored.run.id))
  }),
  http.post('*/api/pipeline-runs/:runId/outcomes', async ({ request, params }) => {
    const stored = pipelinesDb.runs.find((r) => r.run.id === params.runId)
    if (!stored) {
      return runNotFound()
    }
    const a = access(stored.run.projectId)
    if (a instanceof Response) {
      return a
    }
    if (a.level === 'viewer') {
      return problem(403, 'FORBIDDEN', 'You do not have permission to do that.')
    }
    const body = (await request.json()) as Schemas['CreateOutcomeScoreRequest']
    const def = allDefinitions().find((d) => d.pipelineId === stored.run.pipelineId && d.hash === stored.run.definitionHash)
    const declared = def?.outcomes?.find((o) => o.metric === body.metric)
    const value = body.value
    const invalid =
      !declared ||
      typeof value !== 'number' ||
      (declared.kind === 'probability_brier' && value !== 0 && value !== 1) ||
      (body.note ?? '').length > 2000
    if (invalid) {
      return problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors: { value: ['The value is not valid for this metric.'] } })
    }
    if (stored.stages.find((s) => s.id === declared.target.stage)?.state !== 'completed') {
      return targetMissing()
    }
    const now = new Date().toISOString()
    const fanOut = def?.stages.find((s) => s.id === declared.target.stage)?.fanOut
    if (fanOut && declared.prediction) {
      // FR-396, §4.86: a fan-out metric is scored once per branch (here the target artifact's last versions, one per
      // agent in order); branches without a prediction are skipped, and all skipped is 409. D-0.9.0-25: the response is
      // the first branch's score.
      const versions = stored.artifacts.get(declared.prediction.artifact) ?? []
      const path = declared.prediction.path
      const branches = fanOut.agents.flatMap((agent, i) => {
        const content = versions.at(versions.length - fanOut.agents.length + i)?.content
        const read = content === undefined ? undefined : readPath(content, path)
        return typeof read === 'number' && read >= 0 && read <= 1 ? [{ agent, prediction: read }] : []
      })
      if (branches.length === 0) {
        return targetMissing()
      }
      supersede(stored.run.id, declared.metric, now)
      const scores = branches.map(({ agent, prediction: p }) =>
        seedDeclaredOutcome(stored, {
          metric: declared.metric,
          kind: declared.kind,
          value,
          prediction: p,
          score: (p - value) ** 2,
          observedAt: body.observedAt ?? now,
          note: body.note ?? null,
          source: `user:${a.userId}`,
          createdBy: a.userId,
          createdAt: now,
          branch: agent,
        }),
      )
      const [first] = scores
      return first ? HttpResponse.json<Score>(first, { status: 201 }) : targetMissing()
    }
    let prediction: number | null = null
    if (declared.prediction) {
      const content = stored.artifacts.get(declared.prediction.artifact)?.at(-1)?.content
      const read = content === undefined ? undefined : readPath(content, declared.prediction.path)
      if (typeof read !== 'number' || read < 0 || read > 1) {
        return targetMissing()
      }
      prediction = read
    }
    supersede(stored.run.id, declared.metric, now)
    const score = seedDeclaredOutcome(stored, {
      metric: declared.metric,
      kind: declared.kind,
      value,
      prediction,
      score: prediction === null ? value : (prediction - value) ** 2,
      observedAt: body.observedAt ?? now,
      note: body.note ?? null,
      source: `user:${a.userId}`,
      createdBy: a.userId,
      createdAt: now,
    })
    return HttpResponse.json<Score>(score, { status: 201 })
  }),
]
