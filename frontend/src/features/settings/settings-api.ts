import { queryOptions, useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { toApiError } from '../../lib/errors'
import { authKeys, type User } from '../auth/auth-api'

/** FR-590: the saved preferences; `updatedAt` is null while the user has never saved any (the defaults). */
export type UserPreferences = Schemas['UserPreferencesDto']
/** The three values a save sends. */
export type PreferenceValues = Pick<UserPreferences, 'theme' | 'timelineVerbosity' | 'timeZone'>

export const preferencesKeys = {
  all: ['me', 'preferences'] as const,
}

/** FR-590: GET /api/me/preferences (theme, timeline verbosity, time zone; defaults system, detailed, null). */
export const preferencesQueryOptions = queryOptions({
  queryKey: preferencesKeys.all,
  queryFn: async ({ signal }): Promise<UserPreferences> => {
    const { data, error, response } = await api.GET('/api/me/preferences', { signal })
    if (data) {
      return data
    }
    throw toApiError(error, response)
  },
  staleTime: 5 * 60_000,
  retry: false,
})

export function useMyPreferences(enabled = true) {
  return useQuery({ ...preferencesQueryOptions, enabled })
}

/** The next full preferences from the cached ones and a change: `PUT` replaces all three (a missing time zone clears it). */
export function mergePreferences(current: PreferenceValues, change: Partial<PreferenceValues>): PreferenceValues {
  const next = { ...current, ...change }
  return { theme: next.theme, timelineVerbosity: next.timelineVerbosity, timeZone: next.timeZone }
}

async function putPreferences(body: PreferenceValues): Promise<UserPreferences> {
  const { data, error, response } = await api.PUT('/api/me/preferences', { body })
  if (data) {
    return data
  }
  throw toApiError(error, response)
}

/**
 * FR-590: saves a change to the user's preferences (PUT /api/me/preferences with all three values, the others taken
 * from the latest wanted ones, else the cached ones). Fails without a request when the preferences haven't loaded, so a
 * missing value never overwrites a saved one. Resolves to the saved preferences, or `null` when a later save
 * superseded this one (only the latest answer reaches the cache).
 */
export function useSavePreferences() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationKey: [...preferencesKeys.all, 'save'],
    mutationFn: (change: Partial<PreferenceValues>) => savePreferences(queryClient, change),
  })
}

interface SaveQueue {
  /** The preferences the latest save asked for, until it is answered. */
  wanted: PreferenceValues | null
  /** The latest save's number. */
  latest: number
  /** The saves in flight, one after another. */
  chain: Promise<unknown>
}

const saveQueues = new WeakMap<QueryClient, SaveQueue>()

/**
 * Saves run one at a time and the latest wins: a save that a newer one superseded before it was sent isn't sent, and
 * an answer to a superseded save is ignored, so out-of-order answers can never bring back an older choice.
 */
export function savePreferences(queryClient: QueryClient, change: Partial<PreferenceValues>): Promise<UserPreferences | null> {
  const queue = saveQueues.get(queryClient) ?? { wanted: null, latest: 0, chain: Promise.resolve() }
  saveQueues.set(queryClient, queue)
  const base = queue.wanted ?? queryClient.getQueryData<UserPreferences>(preferencesKeys.all)
  if (!base) {
    return Promise.reject(new Error('Preferences have not loaded yet.'))
  }
  const wanted = mergePreferences(base, change)
  queue.wanted = wanted
  queue.latest += 1
  const number = queue.latest
  const run = queue.chain.then(async () => {
    if (number !== queue.latest) {
      return null
    }
    try {
      const saved = await putPreferences(wanted)
      if (number !== queue.latest) {
        return null
      }
      queue.wanted = null
      queryClient.setQueryData(preferencesKeys.all, saved)
      return saved
    } catch (error) {
      if (number !== queue.latest) {
        return null
      }
      queue.wanted = null
      throw error
    }
  })
  queue.chain = run.catch(() => undefined)
  return run
}

/** FR-589: PUT /api/me/avatar (multipart, one part `file`); the answer is the user with the new `avatarUrl`. */
export function useUploadAvatar() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (file: File): Promise<User> => {
      const form = new FormData()
      form.append('file', file, file.name)
      const { data, error, response } = await api.PUT('/api/me/avatar', {
        // The typed body is a placeholder: the request is the multipart form built above.
        body: {},
        bodySerializer: () => form,
      })
      if (data) {
        return data
      }
      throw toApiError(error, response)
    },
    onSuccess: (user) => {
      queryClient.setQueryData(authKeys.me(), user)
    },
  })
}

/** FR-589: DELETE /api/me/avatar; the answer is the user with `avatarUrl` null (initials show). */
export function useRemoveAvatar() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (): Promise<User> => {
      const { data, error, response } = await api.DELETE('/api/me/avatar')
      if (data) {
        return data
      }
      throw toApiError(error, response)
    },
    onSuccess: (user) => {
      queryClient.setQueryData(authKeys.me(), user)
    },
  })
}
