import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { nextId } from './auth'
import { pipelinesDb } from './pipeline-store'
import { problem } from './problem'
import { buildPipelineRuns, buildRunIdOf, buildRunOf } from './build-run-registry'
import { access, currentVersionId, projectsDb, type StoredAgentRun, type StoredProject } from './projects'
import { mockUsage } from './usage'

type Run = StoredAgentRun
type AgentKind = Schemas['AgentKind']

const agents: readonly AgentKind[] = ['idea_refinement', 'spec_generator', 'plan_generator', 'code_generator', 'code_review', 'stack_analyst', 'stack_advisor']

/** Mirrors the agent run read's output cut (FR-612). */
export const maxRunOutputLength = 200_000

/** Mirrors ProjectLimits.MaxPageLimit. */
const maxPageLimit = 100

/** Prompt template version per agent (the `version:` front matter of Agents/Prompts/*.md). */
const promptVersions: Record<AgentKind, string> = {
  idea_refinement: '1',
  spec_generator: '1',
  plan_generator: '1',
  code_generator: '1',
  code_review: '1',
  repository_analyst: '1',
  stack_analyst: '1',
  stack_advisor: '1',
  build_fix: '1',
}

/** Which phase each agent runs in (SPEC §4.1). */
const phaseOf: Record<AgentKind, Schemas['Phase']> = {
  idea_refinement: 'refinement',
  spec_generator: 'specification',
  plan_generator: 'planning',
  code_generator: 'execution',
  code_review: 'review',
  repository_analyst: 'refinement',
  stack_analyst: 'analysis',
  stack_advisor: 'analysis',
  build_fix: 'execution',
}

let runClock = Date.parse('2026-09-01T10:00:00Z')

/**
 * Seeds an agent run (a succeeded Spec Generator run on claude-opus-5-5 unless overridden). Each seeded run is a
 * minute newer than the previous one, so the last seeded is listed first.
 */
export function seedRun(project: StoredProject, overrides: Omit<Partial<Run>, 'agent'> & { agent?: AgentKind } = {}): Run {
  runClock += 60_000
  const agent = overrides.agent ?? 'spec_generator'
  const createdAt = new Date(runClock).toISOString()
  const status = overrides.status ?? 'succeeded'
  const finished = status === 'succeeded' || status === 'failed' || status === 'cancelled'
  const run: Run = {
    id: nextId(),
    releaseVersionId: currentVersionId(project),
    agent,
    stageId: phaseOf[agent],
    stepId: null,
    provider: 'anthropic',
    model: 'claude-opus-5-5',
    promptVersion: promptVersions[agent],
    inputArtifacts: agent === 'spec_generator' ? [{ key: 'project_request', version: 2 }] : [],
    userFeedback: null,
    status,
    attempts: 1,
    inputTokens: 3_412,
    outputTokens: 9_876,
    costEstimate: 0.211,
    durationMs: 48_250,
    error: null,
    createdAt,
    completedAt: finished ? new Date(runClock + 48_250).toISOString() : null,
    output: status === 'succeeded' ? '# Inventory tracker: technical specification\n\n## 1. Overview\nTrack stock levels.' : null,
    outputTruncated: false,
    checkpoint: project.checkpoint,
    agentKey: null,
    presetId: null,
    presetVersion: null,
    toolCallCount: 0,
    credentialLabel: null,
    toolCalls: [],
    warnings: [],
    continuations: status === 'succeeded' ? 0 : null,
    maxOutputTokens: status === 'succeeded' ? 128_000 : null,
    legacyAgentKey: null,
    // FR-605: a finished run's usage (input split and cost) unless the test gives its own; nothing counted yet while
    // the run is unfinished.
    usage: mockUsage(0, 0, 0),
    ...overrides,
  }
  if (overrides.usage === undefined && finished) {
    run.usage = mockUsage(run.inputTokens, run.outputTokens, run.costEstimate)
  }
  project.runs.push(run)
  return run
}

type AgentRunDto = Schemas['PipelineAgentRunDto']

/** The list item omits the output, tool calls and warnings (as `PipelineAgentRunPageDto` items). */
function toListDto(run: Run, runId: string): AgentRunDto {
  // eslint-disable-next-line @typescript-eslint/no-unused-vars
  const { output, outputTruncated, toolCalls, warnings, continuations, maxOutputTokens, ...dto } = run
  return { ...dto, runId }
}

function positiveInt(value: string | null, fallback: number): number | null {
  if (value === null) {
    return fallback
  }
  const n = Number(value)
  return Number.isInteger(n) && n >= 1 ? n : null
}

/** The detail read: the output cut at `maxRunOutputLength`, with the tool calls and warnings. */
function detailDto(run: Run, runId: string): Schemas['PipelineAgentRunDetailDto'] {
  const { output: text, outputTruncated, toolCalls, warnings, continuations, maxOutputTokens } = run
  const truncated = text !== null && text.length > maxRunOutputLength
  return {
    run: toListDto(run, runId),
    output: truncated ? text.slice(0, maxRunOutputLength) : text,
    outputTruncated: truncated || outputTruncated,
    toolCalls,
    warnings,
    continuations,
    maxOutputTokens,
  }
}

/** A Build run's agent runs: those of its release version (a run without one counts as the current version's). */
function versionAgentRuns(project: StoredProject, versionId: string): Run[] {
  return project.runs.filter((r) => (r.releaseVersionId ?? currentVersionId(project)) === versionId)
}

/** FR-612: a Build run the caller may read, or `undefined` for any other run (the engine handlers serve those). */
function buildRunAccess(runId: unknown) {
  const build = buildRunOf(runId)
  if (!build) {
    return undefined
  }
  const a = access(build.project.id)
  return a instanceof Response ? a : { ...a, versionId: build.versionId, runId: String(runId) }
}

export const runHandlers = [
  // FR-612: a Build project's runs, one per release version (`subjectId`), with any engine run a test seeded for it;
  // other projects fall through to the engine's handler.
  http.get('*/api/projects/:id/pipeline-runs', ({ params }) => {
    const a = access(params.id)
    if (a instanceof Response || a.project.kind !== 'sdlc') {
      return undefined
    }
    const seeded = pipelinesDb.runs.filter((r) => r.run.projectId === a.project.id).map((r) => r.run)
    return HttpResponse.json<Schemas['PipelineRunDto'][]>(
      [...buildPipelineRuns(a.project), ...seeded].sort((x, y) => y.startedAt.localeCompare(x.startedAt)),
    )
  }),

  // FR-23, FR-612: a run's agent runs, newest first, paged, optionally of one agent (project viewer).
  http.get('*/api/pipeline-runs/:runId/agent-runs', ({ request, params }) => {
    const a = buildRunAccess(params.runId)
    if (!a || a instanceof Response) {
      return a
    }
    const q = new URL(request.url).searchParams
    const agent = q.get('agent')
    const page = positiveInt(q.get('page'), 1)
    const limit = positiveInt(q.get('limit'), 20)
    const errors: Record<string, string[]> = {}
    if (agent !== null && !agents.includes(agent as AgentKind)) {
      errors.agent = [`agent must be one of ${agents.join(', ')}.`]
    }
    if (page === null) {
      errors.page = ['page must be at least 1.']
    }
    if (limit === null || limit > maxPageLimit) {
      errors.limit = [`limit must be between 1 and ${String(maxPageLimit)}.`]
    }
    if (page === null || limit === null || Object.keys(errors).length > 0) {
      return problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors })
    }
    const items = versionAgentRuns(a.project, a.versionId)
      .filter((r) => agent === null || r.agent === agent)
      .sort((x, y) => y.createdAt.localeCompare(x.createdAt) || y.id.localeCompare(x.id))
    return HttpResponse.json<Schemas['PipelineAgentRunPageDto']>({
      items: items.slice((page - 1) * limit, page * limit).map((r) => toListDto(r, a.runId)),
      page,
      limit,
      total: items.length,
    })
  }),

  // FR-612: an agent run by its id alone (`run.runId` names its release version's run); 404 for an unknown one or one of a
  // project the caller can't see.
  http.get('*/api/agent-runs/:agentRunId', ({ params }) => {
    const project = projectsDb.projects.find((p) => p.runs.some((r) => r.id === params.agentRunId))
    const a = access(project?.id)
    if (a instanceof Response) {
      return a.status === 401 ? a : problem(404, 'NOT_FOUND', 'The agent run was not found.')
    }
    const run = a.project.runs.find((r) => r.id === params.agentRunId)
    if (!run) {
      return problem(404, 'NOT_FOUND', 'The agent run was not found.')
    }
    return HttpResponse.json<Schemas['PipelineAgentRunDetailDto']>(
      detailDto(run, buildRunIdOf(a.project, run.releaseVersionId ?? currentVersionId(a.project))),
    )
  }),

  // FR-23, FR-612: one agent run with its output; 404 for an agent run of another run.
  http.get('*/api/pipeline-runs/:runId/agent-runs/:agentRunId', ({ params }) => {
    const a = buildRunAccess(params.runId)
    if (!a || a instanceof Response) {
      return a
    }
    const run = versionAgentRuns(a.project, a.versionId).find((r) => r.id === params.agentRunId)
    if (!run) {
      return problem(404, 'NOT_FOUND', 'The agent run was not found.')
    }
    return HttpResponse.json<Schemas['PipelineAgentRunDetailDto']>(detailDto(run, a.runId))
  }),
]
