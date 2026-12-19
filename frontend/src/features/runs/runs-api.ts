import { keepPreviousData, useQuery } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { agentKindLabels, allPhases, artifactTypeLabels, phaseLabels } from '../projects/labels'
import { useProjectAccess } from '../projects/project-context'
import { projectKeys, unwrap } from '../projects/projects-api'
import { buildRunId } from './build-runs'

/** FR-612: an agent run of a Build project's run (the engine's agent run; `stageId` is the SDLC phase). */
export type AgentRun = Schemas['PipelineAgentRunDto']
/** FR-612: an agent run with its output, tool calls and warnings. */
export type AgentRunDetail = Schemas['PipelineAgentRunDetailDto']
export type AgentRunPage = Schemas['PipelineAgentRunPageDto']
export type AgentKind = Schemas['AgentKind']
export type AgentRunStatus = Schemas['AgentRunStatus']
export type ArtifactType = Schemas['ArtifactType']

/** Rows per page on /build/:id/runs. */
export const RUNS_PAGE_SIZE = 20

export const isAgentKind = (key: string): key is AgentKind => Object.hasOwn(agentKindLabels, key)
export const isArtifactType = (key: string): key is ArtifactType => Object.hasOwn(artifactTypeLabels, key)

/** An agent key in words (the SDLC's agents; any other key as recorded). */
export const agentLabel = (key: string): string => (isAgentKind(key) ? agentKindLabels[key] : key)

/** An agent run's stage in words: the SDLC phase it ran in (any other stage id as recorded). */
export function stageLabel(stageId: string): string {
  const phase = allPhases.find((p) => p === stageId)
  return phase ? phaseLabels[phase] : stageId
}

/**
 * Query keys, all under `projectKeys.runs(id)` so one live `run` event refreshes every runs view (FR-46). `releaseVersionId`
 * is the version on screen (`undefined`: the current one), whose run the agent runs are read from.
 */
export const runKeys = {
  all: (id: string) => projectKeys.runs(id),
  list: (id: string, agent: AgentKind | null, page: number, releaseVersionId?: string) =>
    [...projectKeys.runs(id), 'list', agent ?? 'all', page, releaseVersionId ?? 'current'] as const,
  detail: (id: string, runId: string) => [...projectKeys.runs(id), 'detail', runId] as const,
}

/** The release version a Build page reads runs for: the one on screen, else the project's current one. */
export interface RunScope {
  projectId: string
  /** `useProjectAccess().releaseVersionId`: a past version on screen, `undefined` for the current one. */
  releaseVersionId: string | undefined
  /** `ProjectDto.releaseVersionId`: the project's current version. */
  currentReleaseVersionId: string | null
}

const versionOf = (scope: RunScope) => scope.releaseVersionId ?? scope.currentReleaseVersionId

/**
 * FR-23, FR-612: the release version's agent runs, newest first, paged, optionally for one agent (FR-62), read from
 * the version's run (`PipelineRunDto.subjectId`). A version without a run yet has no agent runs.
 */
export function useRuns(scope: RunScope, agent: AgentKind | null, page: number) {
  const { projectId, releaseVersionId } = scope
  const versionId = versionOf(scope)
  return useQuery({
    // The version's id last: the current version is `undefined` on screen until the project names it.
    queryKey: [...runKeys.list(projectId, agent, page, releaseVersionId), versionId],
    queryFn: async ({ client, signal }): Promise<AgentRunPage> => {
      const runId = await buildRunId(client, projectId, versionId)
      if (runId === null) {
        return { items: [], page, limit: RUNS_PAGE_SIZE, total: 0 }
      }
      return unwrap(
        await api.GET('/api/pipeline-runs/{runId}/agent-runs', {
          params: { path: { runId }, query: { page, limit: RUNS_PAGE_SIZE, ...(agent ? { agent } : {}) } },
          signal,
        }),
      )
    },
    placeholderData: keepPreviousData,
  })
}

/**
 * FR-23, FR-612: one agent run by its id, of any release version's run (`run.runId` names it), with its output (`null`
 * until it succeeds; cut at 200,000 characters), tool calls and warnings. NOT_FOUND for an unknown agent run.
 */
export function useRun(projectId: string, agentRunId: string | null) {
  return useQuery({
    queryKey: runKeys.detail(projectId, agentRunId ?? ''),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/agent-runs/{agentRunId}', { params: { path: { agentRunId: agentRunId ?? '' } }, signal })),
    enabled: agentRunId !== null,
  })
}

/** The run scope of the Build page on screen (inside the project layout). */
export function useRunScope(): RunScope {
  const { project, releaseVersionId } = useProjectAccess()
  return { projectId: project.id, releaseVersionId, currentReleaseVersionId: project.releaseVersionId }
}
