import { useMutation, useQueries, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'

import { api, type Schemas } from '../../api/client'
import { toApiError } from '../../lib/errors'
import { unwrap } from '../projects/projects-api'
import { appKeys } from './apps-api'

/** FR-486, FR-500: one of an app's grants (the workflow, its scope and the grant's §4.109 state). */
export type AppGrant = Schemas['AppGrantDto']
export type AppGrantState = Schemas['AppPackAccessState']
/** FR-523: a workflow secret the app may provide, with its state and last 4 characters. Never a value. */
export type AppPackSecret = Schemas['AppPackSecretDto']

export const accessKeys = {
  all: (appId: string) => [...appKeys.detail(appId), 'access'] as const,
  grants: (appId: string) => [...accessKeys.all(appId), 'grants'] as const,
  secrets: (appId: string, slug: string) => [...accessKeys.all(appId), 'secrets', slug] as const,
}

const appPath = (appId: string) => ({ params: { path: { appId } } })

/** After a grant changes: the grants, and the app's workflow count on its page and in the list. */
function useRefreshAccess(appId: string) {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: accessKeys.grants(appId) }),
      queryClient.invalidateQueries({ queryKey: appKeys.detail(appId), exact: true }),
      queryClient.invalidateQueries({ queryKey: appKeys.list() }),
    ])
}

/** FR-486, FR-500: the app's grants in every state, most recently changed first (owner). */
export function useAppAccess(appId: string | null) {
  return useQuery({
    enabled: appId !== null,
    queryKey: accessKeys.grants(appId ?? ''),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/apps/{appId}/access', { ...appPath(appId ?? ''), signal })),
  })
}

/** FR-486: request (or request again) a workflow's scope for the app. A repeat is a no-op (200). */
export function useRequestAppAccess(appId: string) {
  const refresh = useRefreshAccess(appId)
  return useMutation({
    mutationFn: async (packSlug: string) => unwrap(await api.POST('/api/apps/{appId}/access', { ...appPath(appId), body: { packSlug } })),
    onSuccess: refresh,
  })
}

/** FR-487: remove the app's grant. Its secret values are kept, so requesting it again doesn't lose them. */
export function useRemoveAppAccess(appId: string) {
  const refresh = useRefreshAccess(appId)
  return useMutation({
    mutationFn: async (slug: string) => {
      const { error, response } = await api.DELETE('/api/apps/{appId}/access/{slug}', { params: { path: { appId, slug } } })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onSuccess: refresh,
  })
}

const secretsQuery = (appId: string, slug: string) => ({
  queryKey: accessKeys.secrets(appId, slug),
  queryFn: async ({ signal }: { signal: AbortSignal }) =>
    unwrap(await api.GET('/api/apps/{appId}/access/{slug}/secrets', { params: { path: { appId, slug } }, signal })),
})

/** FR-523: per grant, the workflow's `either` and `consumer` secrets with their state (never a value). */
export function useAppPackSecretsFor(appId: string, slugs: readonly string[]) {
  return useQueries({ queries: slugs.map((slug) => secretsQuery(appId, slug)) })
}

/**
 * FR-523: give or replace a value (or, with `value: null`, confirm the hosts for the stored one).
 *
 * Deliberately not a TanStack mutation: a mutation keeps its variables (the value) in the mutation cache. Here the value
 * goes from the caller straight into the request body; only the answer (state and last 4 characters, never the value)
 * reaches the query cache.
 */
export function useSaveAppPackSecret(appId: string, slug: string) {
  const queryClient = useQueryClient()
  const [pending, setPending] = useState(false)
  const save = async (name: string, value: string | null, confirmHosts: readonly string[]): Promise<AppPackSecret> => {
    setPending(true)
    try {
      const saved = unwrap(
        await api.PUT('/api/apps/{appId}/access/{slug}/secrets/{name}', {
          params: { path: { appId, slug, name } },
          body: { value, confirmHosts: [...confirmHosts] },
        }),
      )
      queryClient.setQueryData<AppPackSecret[]>(accessKeys.secrets(appId, slug), (list) => list?.map((s) => (s.name === saved.name ? saved : s)))
      return saved
    } finally {
      setPending(false)
    }
  }
  return { save, pending }
}

/** FR-523: remove the app's value (a no-op when none is stored). */
export function useRemoveAppPackSecret(appId: string, slug: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (name: string) => {
      const { error, response } = await api.DELETE('/api/apps/{appId}/access/{slug}/secrets/{name}', { params: { path: { appId, slug, name } } })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: accessKeys.secrets(appId, slug) }),
  })
}
