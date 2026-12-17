import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { isApiError, toApiError } from '../../lib/errors'
import { unwrap, useProjects } from '../projects/projects-api'

/** FR-591: the caller's whole notification table (groups, email status, digest hour, channel limit). */
export type NotificationRules = Schemas['NotificationRulesDto']
export type NotificationRule = Schemas['NotificationRuleDto']
export type NotificationRuleInput = Schemas['NotificationRuleInput']
/** FR-592: a personal channel; Slack and Teams targets come back masked. */
export type PersonalChannel = Schemas['PersonalNotificationChannelDto']
export type PersonalChannels = Schemas['PersonalNotificationChannelsDto']
export type CreatePersonalChannel = Schemas['CreatePersonalNotificationChannelRequest']
export type UpdatePersonalChannel = Schemas['UpdatePersonalNotificationChannelRequest']
export type PersonalChannelTest = Schemas['PersonalNotificationChannelTestDto']

export const notificationSettingsKeys = {
  rules: ['me', 'notification-rules'] as const,
  channels: ['me', 'notification-channels'] as const,
}

export const notificationRulesQueryOptions = queryOptions({
  queryKey: notificationSettingsKeys.rules,
  queryFn: async ({ signal }) => unwrap(await api.GET('/api/me/notification-rules', { signal })),
})

/** FR-591: GET /api/me/notification-rules. */
export function useNotificationRules() {
  return useQuery(notificationRulesQueryOptions)
}

/** FR-591: PUT /api/me/notification-rules replaces the whole table (an event left out returns to its default). */
export function useSaveNotificationRules() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (rules: NotificationRuleInput[]) => unwrap(await api.PUT('/api/me/notification-rules', { body: { rules } })),
    onSuccess: (saved) => {
      queryClient.setQueryData(notificationSettingsKeys.rules, saved)
    },
  })
}

/** FR-592: GET /api/me/notification-channels (oldest first, with the limit). */
export function usePersonalChannels() {
  return useQuery({
    queryKey: notificationSettingsKeys.channels,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/me/notification-channels', { signal })),
  })
}

function useInvalidateChannels() {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: notificationSettingsKeys.channels })
}

/** FR-592: POST /api/me/notification-channels (409 LIMIT_EXCEEDED for a sixth). */
export function useCreatePersonalChannel() {
  const invalidate = useInvalidateChannels()
  return useMutation({
    mutationFn: async (body: CreatePersonalChannel) => unwrap(await api.POST('/api/me/notification-channels', { body })),
    onSettled: invalidate,
  })
}

/** FR-592: PATCH /api/me/notification-channels/{id}; the type stays and omitted fields are kept. */
export function useUpdatePersonalChannel() {
  const invalidate = useInvalidateChannels()
  return useMutation({
    mutationFn: async ({ id, body }: { id: string; body: UpdatePersonalChannel }) =>
      unwrap(await api.PATCH('/api/me/notification-channels/{id}', { params: { path: { id } }, body })),
    onSettled: invalidate,
  })
}

/** FR-592: DELETE /api/me/notification-channels/{id}. */
export function useDeletePersonalChannel() {
  const invalidate = useInvalidateChannels()
  return useMutation({
    mutationFn: async (id: string) => {
      const { error, response } = await api.DELETE('/api/me/notification-channels/{id}', { params: { path: { id } } })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onSettled: invalidate,
  })
}

/** FR-592: POST /api/me/notification-channels/{id}/test sends one message now (429 RATE_LIMITED after 5 a minute). */
export function useTestPersonalChannel() {
  const invalidate = useInvalidateChannels()
  return useMutation({
    mutationFn: async (id: string) =>
      unwrap(await api.POST('/api/me/notification-channels/{id}/test', { params: { path: { id } } })),
    onError: (error) => {
      // The channel is gone (removed elsewhere): refresh the list, as the copy says.
      if (isApiError(error, 'NOT_FOUND')) {
        void invalidate()
      }
    },
  })
}

/** The project lists for the links to each project's own channels (both kinds, by name; up to 100 each). */
export function useMemberProjects() {
  const build = useProjects({ kind: 'sdlc', sortBy: 'name', sortOrder: 'asc', limit: 100 })
  const engine = useProjects({ kind: 'engine', sortBy: 'name', sortOrder: 'asc', limit: 100 })
  return { build, engine }
}
