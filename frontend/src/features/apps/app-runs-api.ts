import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { toApiError } from '../../lib/errors'
import { unwrap } from '../projects/projects-api'
import { appKeys, useApps } from './apps-api'

/** FR-500: one of the app's runs (workflow slug, pipeline, version, subject, status) and the workspace it runs in. */
export type AppRun = Schemas['AppRunDto']
/** FR-500, §4.112: one of the app's workspaces (a workflow and subject), with its run count. */
export type AppWorkspace = Schemas['AppWorkspaceDto']
export type AppRunStatus = Schemas['GenericRunStatus']

/** The filters the runs page sends (each optional; SPEC FR-500). */
export interface AppRunFilters {
  workflow?: string
  subject?: string
  status?: AppRunStatus
  /** The pinned workflow version, e.g. `1.2.0`. */
  version?: string
  /** Started on or after this day (`YYYY-MM-DD`, UTC). */
  from?: string
  /** Started on or before this day (`YYYY-MM-DD`, UTC). */
  to?: string
}

/** FR-500: runs per page ("Load more" follows `nextCursor`). */
export const APP_RUNS_PAGE_SIZE = 25

export const appRunKeys = {
  runs: (appId: string, filters: AppRunFilters) => [...appKeys.detail(appId), 'runs', filters] as const,
  allRuns: (appId: string) => [...appKeys.detail(appId), 'runs'] as const,
  workspaces: (appId: string) => [...appKeys.detail(appId), 'workspaces'] as const,
}

/**
 * FR-497, FR-500: whether the signed-in user owns the app. `GET /api/apps` lists only the caller's own apps, so an admin
 * reading someone else's app gets `false` (the owner-only routes answer 404 for them).
 */
export function useOwnsApp(appId: string): { pending: boolean; owns: boolean } {
  const apps = useApps()
  return { pending: apps.isPending, owns: apps.data?.some((a) => a.id === appId) === true }
}

/** FR-500: GET /api/apps/{appId}/runs, newest first, filtered, cursor-paged (owner). */
export function useAppRuns(appId: string, filters: AppRunFilters, enabled = true) {
  return useInfiniteQuery({
    queryKey: appRunKeys.runs(appId, filters),
    queryFn: async ({ pageParam, signal }) =>
      unwrap(
        await api.GET('/api/apps/{appId}/runs', {
          params: {
            path: { appId },
            query: {
              limit: APP_RUNS_PAGE_SIZE,
              ...(filters.workflow ? { workflow: filters.workflow } : {}),
              ...(filters.subject ? { subject: filters.subject } : {}),
              ...(filters.status ? { status: filters.status } : {}),
              ...(filters.version ? { version: filters.version } : {}),
              // Whole UTC days: `from` at its start, `to` at its end.
              ...(filters.from ? { from: `${filters.from}T00:00:00Z` } : {}),
              ...(filters.to ? { to: `${filters.to}T23:59:59.999Z` } : {}),
              ...(pageParam ? { cursor: pageParam } : {}),
            },
          },
          signal,
        }),
      ),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    enabled,
  })
}

/** FR-500, §4.112: GET /api/apps/{appId}/workspaces, newest first (owner). */
export function useAppWorkspaces(appId: string, enabled = true) {
  return useQuery({
    queryKey: appRunKeys.workspaces(appId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/apps/{appId}/workspaces', { params: { path: { appId } }, signal })),
    enabled,
  })
}

/** §4.112: DELETE /api/apps/{appId}/workspaces/{workspaceId} deletes the workspace with its runs and artifacts (owner). */
export function useDeleteAppWorkspace(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (workspaceId: string) => {
      const { error, response } = await api.DELETE('/api/apps/{appId}/workspaces/{workspaceId}', {
        params: { path: { appId, workspaceId } },
      })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    // A 404 (already deleted) refreshes too, so the stale row goes.
    onSettled: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: appRunKeys.workspaces(appId) }),
        queryClient.invalidateQueries({ queryKey: appRunKeys.allRuns(appId) }),
      ]),
  })
}
