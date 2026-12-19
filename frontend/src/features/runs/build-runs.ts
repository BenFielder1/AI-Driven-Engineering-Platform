import type { QueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { projectKeys, unwrap } from '../projects/projects-api'

type PipelineRun = Schemas['PipelineRunDto']

/** A new release version's run shows up within this long (live `run` events refresh it sooner). */
const BUILD_RUNS_STALE_MS = 30_000

/**
 * The project's pipeline runs, one cached query for every Build runs view. Under `projectKeys.runs(id)`, so a live
 * `run` event (FR-46) marks it stale with the agent-run lists that read it.
 */
export const buildRunsKey = (projectId: string) => [...projectKeys.runs(projectId), 'pipeline-runs'] as const

/** FR-612: a Build project's runs, one per release version (`subjectId`), newest first as the API lists them. */
async function versionRuns(queryClient: QueryClient, projectId: string): Promise<PipelineRun[]> {
  const runs = await queryClient.query({
    queryKey: buildRunsKey(projectId),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/projects/{id}/pipeline-runs', { params: { path: { id: projectId } }, signal })),
    staleTime: BUILD_RUNS_STALE_MS,
  })
  return runs.filter((r) => r.subjectId != null)
}

/**
 * FR-612: the run of one release version (the newest, should there be more), or the newest version's run when the
 * project has no current version id; `null` while the version has no run yet.
 */
export async function buildRunId(queryClient: QueryClient, projectId: string, releaseVersionId: string | null): Promise<string | null> {
  const runs = await versionRuns(queryClient, projectId)
  const run = releaseVersionId === null ? runs[0] : runs.find((r) => r.subjectId === releaseVersionId)
  return run?.id ?? null
}
