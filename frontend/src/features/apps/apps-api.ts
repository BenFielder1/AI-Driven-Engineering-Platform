import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { toApiError } from '../../lib/errors'
import { unwrap } from '../projects/projects-api'

export type DeveloperApp = Schemas['DeveloperAppDto']
export type DeveloperAppDetail = Schemas['DeveloperAppDetailDto']
export type DeveloperAppEndpoints = Schemas['DeveloperAppEndpointsDto']
export type CreateDeveloperAppRequest = Schemas['CreateDeveloperAppRequest']
export type UpdateDeveloperAppRequest = Schemas['UpdateDeveloperAppRequest']
/** FR-472: the create response. `clientSecret` is shown once: it never goes into the query cache. */
export type CreatedDeveloperApp = Schemas['CreatedDeveloperAppDto']
/** FR-473: a rotated secret, shown once. */
export type DeveloperAppSecret = Schemas['DeveloperAppSecretDto']
/** FR-475: an initial access token, shown once. */
export type CreatedInitialAccessToken = Schemas['CreatedInitialAccessTokenDto']

export const appKeys = {
  all: ['apps'] as const,
  list: () => [...appKeys.all, 'list'] as const,
  detail: (id: string) => [...appKeys.all, 'detail', id] as const,
}

/**
 * Mutations whose response carries a secret (FR-473, FR-475, FR-476): the mutation's own state is dropped as soon as
 * nothing observes it, so the secret lives only in the component state of the view that shows it.
 */
const SECRET_MUTATION = { gcTime: 0 } as const

/** FR-472, FR-476: the signed-in user's apps (never with a secret). */
export function useApps() {
  return useQuery({
    queryKey: appKeys.list(),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/apps', { signal })),
  })
}

/** FR-476: one app with its endpoints (never with a secret). */
export function useApp(appId: string) {
  return useQuery({
    queryKey: appKeys.detail(appId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/apps/{appId}', { params: { path: { appId } }, signal })),
  })
}

/**
 * FR-472: creates an app. Only the app (without the secret) is cached; the caller holds the secret in component state
 * for the one view that shows it.
 */
export function useCreateApp() {
  const queryClient = useQueryClient()
  return useMutation({
    ...SECRET_MUTATION,
    mutationFn: async (body: CreateDeveloperAppRequest) => unwrap(await api.POST('/api/apps', { body })),
    onSuccess: ({ app }) => {
      queryClient.setQueryData(appKeys.detail(app.id), app)
      return queryClient.invalidateQueries({ queryKey: appKeys.list() })
    },
  })
}

/** FR-472: edits the name, description and website (`""` clears the optional ones); `version` guards the write. */
export function useUpdateApp(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: UpdateDeveloperAppRequest) =>
      unwrap(await api.PATCH('/api/apps/{appId}', { params: { path: { appId } }, body })),
    onSuccess: (app) => {
      queryClient.setQueryData(appKeys.detail(appId), app)
      return queryClient.invalidateQueries({ queryKey: appKeys.list() })
    },
  })
}

/** FR-472: deletes the app and its client; the list refreshes. */
export function useDeleteApp(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async () => {
      const { error, response } = await api.DELETE('/api/apps/{appId}', { params: { path: { appId } } })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    // The detail query is dropped by the page after it has navigated away (removing it while observed refetches a 404).
    onSuccess: () => queryClient.invalidateQueries({ queryKey: appKeys.list() }),
  })
}

/** FR-473: replaces the client secret at once (the old one stops working). The new secret is not cached. */
export function useRotateAppSecret(appId: string) {
  return useMutation({
    ...SECRET_MUTATION,
    mutationFn: async () => unwrap(await api.POST('/api/apps/{appId}/secret', { params: { path: { appId } } })),
  })
}

/** FR-473: disables or enables the app. */
export function useSetAppStatus(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (action: 'disable' | 'enable') =>
      unwrap(
        action === 'disable'
          ? await api.POST('/api/apps/{appId}/disable', { params: { path: { appId } } })
          : await api.POST('/api/apps/{appId}/enable', { params: { path: { appId } } }),
      ),
    onSuccess: (app) => {
      queryClient.setQueryData(appKeys.detail(appId), app)
      return queryClient.invalidateQueries({ queryKey: appKeys.list() })
    },
  })
}

/** FR-475: a one-hour, one-use initial access token for `POST /connect/register`. Not cached. */
export function useCreateInitialAccessToken() {
  return useMutation({
    ...SECRET_MUTATION,
    mutationFn: async () => unwrap(await api.POST('/api/apps/initial-access-tokens')),
  })
}
