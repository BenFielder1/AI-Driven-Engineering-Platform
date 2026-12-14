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

/** `YYYY-MM-DD` → the next day's start in UTC (`2026-12-31` → `2027-01-01T00:00:00Z`): the API's `to` is exclusive. */
export function nextDayStart(day: string): string {
  const next = new Date(`${day}T00:00:00Z`)
  next.setUTCDate(next.getUTCDate() + 1)
  return `${next.toISOString().slice(0, 10)}T00:00:00Z`
}

/** FR-500: runs per page, per status asked for ("Load more" follows each `nextCursor`). */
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
export function useOwnsApp(appId: string): { pending: boolean; owns: boolean; error: unknown; retry: () => void } {
  const apps = useApps()
  return {
    pending: apps.isPending,
    owns: apps.data?.some((a) => a.id === appId) === true,
    // Not knowing whether the user owns the app is an error to retry, not "not the owner".
    error: apps.isError ? apps.error : null,
    retry: () => void apps.refetch(),
  }
}

/**
 * A page's cursor per status the page asks for: one (the filter's, or none), or two when "Running" asks for `running`
 * and `active` (D-1.0.0-100). `null` is a status's first page; a status that has no more pages is left out.
 */
type RunCursors = Partial<Record<AppRunStatus | 'any', string | null>>

/** D-1.0.0-100: the API statuses a filter asks for; "Running" (`running`) matches `active` too. */
export function statusesFor(status: AppRunStatus | undefined): (AppRunStatus | 'any')[] {
  return status === undefined ? ['any'] : status === 'running' ? ['running', 'active'] : [status]
}

/** Each status's first page. */
function firstPages(status: AppRunStatus | undefined): RunCursors {
  return Object.fromEntries(statusesFor(status).map((s) => [s, null]))
}

async function fetchRuns(appId: string, filters: AppRunFilters, status: AppRunStatus | 'any', cursor: string | null, signal: AbortSignal) {
  return unwrap(
    await api.GET('/api/apps/{appId}/runs', {
      params: {
        path: { appId },
        query: {
          limit: APP_RUNS_PAGE_SIZE,
          ...(filters.workflow ? { workflow: filters.workflow } : {}),
          ...(filters.subject ? { subject: filters.subject } : {}),
          ...(status !== 'any' ? { status } : {}),
          ...(filters.version ? { version: filters.version } : {}),
          // Whole UTC days: `from` at its start; `to` is exclusive (StartedAt < to), so the start of the next day.
          ...(filters.from ? { from: `${filters.from}T00:00:00Z` } : {}),
          ...(filters.to ? { to: nextDayStart(filters.to) } : {}),
          ...(cursor ? { cursor } : {}),
        },
      },
      signal,
    }),
  )
}

/**
 * FR-500: GET /api/apps/{appId}/runs, newest first, filtered, cursor-paged (owner). D-1.0.0-100: the "Running" filter
 * asks for `running` and `active` (the API takes one status) and merges each page's runs newest first.
 */
export function useAppRuns(appId: string, filters: AppRunFilters, enabled = true) {
  return useInfiniteQuery({
    queryKey: appRunKeys.runs(appId, filters),
    queryFn: async ({ pageParam, signal }) => {
      const wanted = Object.entries(pageParam) as [AppRunStatus | 'any', string | null][]
      const pages = await Promise.all(wanted.map(async ([status, cursor]) => [status, await fetchRuns(appId, filters, status, cursor, signal)] as const))
      const items = pages.flatMap(([, page]) => page.items)
      if (pages.length > 1) {
        items.sort((a, b) => Date.parse(b.startedAt) - Date.parse(a.startedAt))
      }
      const next: RunCursors = Object.fromEntries(pages.flatMap(([status, page]) => (page.nextCursor ? [[status, page.nextCursor]] : [])))
      return { items, next: Object.keys(next).length > 0 ? next : null }
    },
    initialPageParam: firstPages(filters.status),
    getNextPageParam: (last) => last.next ?? undefined,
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
