import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { toApiError } from '../../lib/errors'
import { unwrap } from '../projects/projects-api'
import { appKeys } from './apps-api'

/** FR-498: one of an app's webhooks (never with a secret). */
export type AppWebhook = Schemas['AppWebhookDto']
/** FR-498: a webhook with its signing secret, shown once (create and rotate). Never cached. */
export type AppWebhookWithSecret = Schemas['AppWebhookWithSecretDto']
export type AppWebhookDelivery = Schemas['AppWebhookDeliveryDto']
export type AppWebhookDeliveryStatus = Schemas['AppWebhookDeliveryStatus']
export type CreateAppWebhookRequest = Schemas['CreateAppWebhookRequest']
export type UpdateAppWebhookRequest = Schemas['UpdateAppWebhookRequest']

/** FR-498: deliveries per page ("Load more" follows `nextCursor`). */
export const APP_WEBHOOK_DELIVERIES_PAGE_SIZE = 20

export const appWebhookKeys = {
  list: (appId: string) => [...appKeys.detail(appId), 'webhooks'] as const,
  deliveries: (appId: string, webhookId: string) => [...appKeys.detail(appId), 'webhooks', webhookId, 'deliveries'] as const,
}

/** The secret-bearing responses (create, rotate) live only in the component state of the view that shows them. */
const SECRET_MUTATION = { gcTime: 0 } as const

/** FR-498: GET /api/apps/{appId}/webhooks, oldest first (owner). */
export function useAppWebhooks(appId: string, enabled = true) {
  return useQuery({
    queryKey: appWebhookKeys.list(appId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/apps/{appId}/webhooks', { params: { path: { appId } }, signal })),
    enabled,
  })
}

/** FR-498: adds a webhook; the list refreshes without the secret, which the caller shows once. */
export function useCreateAppWebhook(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    ...SECRET_MUTATION,
    mutationFn: async (body: CreateAppWebhookRequest) =>
      unwrap(await api.POST('/api/apps/{appId}/webhooks', { params: { path: { appId } }, body })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: appWebhookKeys.list(appId) }),
  })
}

/** FR-498: changes the URL or events, or pauses or resumes (resuming clears the failure streak). */
export function useUpdateAppWebhook(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ webhookId, body }: { webhookId: string; body: UpdateAppWebhookRequest }) =>
      unwrap(await api.PATCH('/api/apps/{appId}/webhooks/{webhookId}', { params: { path: { appId, webhookId } }, body })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: appWebhookKeys.list(appId) }),
  })
}

/** FR-498: deletes the webhook and its deliveries. A 404 (already gone) refreshes the list too. */
export function useDeleteAppWebhook(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (webhookId: string) => {
      const { error, response } = await api.DELETE('/api/apps/{appId}/webhooks/{webhookId}', {
        params: { path: { appId, webhookId } },
      })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onSettled: () => queryClient.invalidateQueries({ queryKey: appWebhookKeys.list(appId) }),
  })
}

/** FR-498: a new signing secret, shown once; the previous one also signs for 24 hours. */
export function useRotateAppWebhookSecret(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    ...SECRET_MUTATION,
    mutationFn: async (webhookId: string) =>
      unwrap(await api.POST('/api/apps/{appId}/webhooks/{webhookId}/rotate', { params: { path: { appId, webhookId } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: appWebhookKeys.list(appId) }),
  })
}

/** FR-498, D-1.0.0-64: queues a signed `ping`; the webhook's deliveries refresh. */
export function useTestAppWebhook(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (webhookId: string) =>
      unwrap(await api.POST('/api/apps/{appId}/webhooks/{webhookId}/test', { params: { path: { appId, webhookId } } })),
    // A 409 (paused elsewhere) or 404 (deleted) means the list is stale too.
    onSettled: (_delivery, _error, webhookId) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: appWebhookKeys.list(appId), exact: true }),
        queryClient.invalidateQueries({ queryKey: appWebhookKeys.deliveries(appId, webhookId) }),
      ]),
  })
}

/** FR-498, §4.114: the webhook's deliveries of the last 30 days, newest first, cursor-paged (owner). */
export function useAppWebhookDeliveries(appId: string, webhookId: string) {
  return useInfiniteQuery({
    queryKey: appWebhookKeys.deliveries(appId, webhookId),
    queryFn: async ({ pageParam, signal }) =>
      unwrap(
        await api.GET('/api/apps/{appId}/webhooks/{webhookId}/deliveries', {
          params: {
            path: { appId, webhookId },
            query: { limit: APP_WEBHOOK_DELIVERIES_PAGE_SIZE, ...(pageParam ? { cursor: pageParam } : {}) },
          },
          signal,
        }),
      ),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.nextCursor ?? undefined,
  })
}
