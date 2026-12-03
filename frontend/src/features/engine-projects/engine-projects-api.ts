import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { projectKeys, unwrap, useProjects, type ProjectListParams } from '../projects/projects-api'

export type EngineProjectSummary = Schemas['ProjectSummaryDto']
export type CreateEngineProjectRequest = Schemas['CreateEngineProjectRequest']
export type PackKind = Schemas['PackKind']

/** Rows per page on /engine. */
export const ENGINE_PROJECTS_PAGE_SIZE = 20

/** FR-445: the caller's engine projects (`GET /api/projects?kind=engine`), searched, sorted and paged. */
export function useEngineProjects(params: Omit<ProjectListParams, 'kind'>) {
  return useProjects({ ...params, kind: 'engine' })
}

/** An official pack offered by /engine/new and shown on the Pack page (`GET /api/packs`). */
export type OfficialPack = Schemas['PackSummaryDto']

export const packKeys = {
  official: () => ['packs', 'official'] as const,
}

/**
 * FR-441, FR-451: the official packs (`GET /api/packs?kind=official`), ordered by title, each with the pipelines it
 * registers. `slug` is the `packId` `POST /api/engine-projects` takes. The catalogue only changes with a deploy.
 */
export function useOfficialPacks() {
  return useQuery({
    queryKey: packKeys.official(),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/packs', { params: { query: { kind: 'official' } }, signal })),
    staleTime: 5 * 60_000,
  })
}

/** FR-441: create an engine project (`POST /api/engine-projects`); the lists refresh. */
export function useCreateEngineProject() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: CreateEngineProjectRequest) => unwrap(await api.POST('/api/engine-projects', { body })),
    onSuccess: (project) => {
      queryClient.setQueryData(projectKeys.detail(project.id), project)
      return queryClient.invalidateQueries({ queryKey: projectKeys.lists() })
    },
  })
}
