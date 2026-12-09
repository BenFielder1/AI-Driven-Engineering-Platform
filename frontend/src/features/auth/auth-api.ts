import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { isApiError, toApiError } from '../../lib/errors'

export type User = Schemas['UserDto']

export const authKeys = {
  all: ['auth'] as const,
  me: () => [...authKeys.all, 'me'] as const,
  providers: () => [...authKeys.all, 'providers'] as const,
}

/** GET /api/auth/me: the signed-in user, or `null` when signed out (401). */
export const meQueryOptions = queryOptions({
  queryKey: authKeys.me(),
  queryFn: async ({ signal }): Promise<User | null> => {
    const { data, error, response } = await api.GET('/api/auth/me', { signal })
    if (data) {
      return data
    }
    if (response.status === 401) {
      return null
    }
    throw toApiError(error, response)
  },
  staleTime: 60_000,
  retry: false,
})

export function useMe() {
  return useQuery(meQueryOptions)
}

/** The signed-in user inside the authenticated shell (the route guard guarantees it is loaded). */
export function useCurrentUser(): User | null {
  return useQuery(meQueryOptions).data ?? null
}

export const providersQueryOptions = queryOptions({
  queryKey: authKeys.providers(),
  queryFn: async ({ signal }): Promise<Schemas['AuthProvidersDto']> => {
    const { data, error, response } = await api.GET('/api/auth/providers', { signal })
    if (data) {
      return data
    }
    throw toApiError(error, response)
  },
  staleTime: 5 * 60_000,
})

export function useAuthProviders() {
  return useQuery(providersQueryOptions)
}

/** FR-177: PATCH /api/auth/me: the signed-in user's own preferences. */
export function useUpdateMe() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: Schemas['UpdateCurrentUserRequest']): Promise<User> => {
      const { data, error, response } = await api.PATCH('/api/auth/me', { body })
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

/** FR-1 sign-in. On success the session cookie is set; `me` is refetched so guards see the user. */
export function useLogin() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: Schemas['LoginRequest']) => {
      const { error, response } = await api.POST('/api/auth/login', { body })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onSuccess: () => queryClient.query({ ...meQueryOptions, staleTime: 0 }),
  })
}

/** FR-1 registration: 201 signs the user in, so the returned user seeds `me`. */
export function useRegister() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: Schemas['RegisterRequest']) => {
      const { data, error, response } = await api.POST('/api/auth/register', { body })
      if (!data) {
        throw toApiError(error, response)
      }
      return data
    },
    onSuccess: (user) => {
      queryClient.setQueryData(authKeys.me(), user)
    },
  })
}

/** FR-1 sign-out. Clears every cached query so no previous user's data survives. */
export function useLogout() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async () => {
      const { error, response } = await api.POST('/api/auth/logout')
      // 401 means the session had already ended: treat as signed out.
      if (!response.ok && response.status !== 401) {
        throw toApiError(error, response)
      }
    },
    onSuccess: () => {
      queryClient.clear()
      queryClient.setQueryData(authKeys.me(), null)
    },
  })
}

/** Full-page navigation targets for the GitHub OAuth flow (FR-2); handled by the API, not the SPA router. */
export function githubSignInHref(returnUrl: string): string {
  return `/api/auth/github?returnUrl=${encodeURIComponent(returnUrl)}`
}

export function githubLinkHref(returnUrl = '/account'): string {
  return `/api/auth/github/link?returnUrl=${encodeURIComponent(returnUrl)}`
}

/**
 * FR-483: asks for a verification link for the signed-in account's email (202). 409 CONFLICT when it is already verified
 * or this server can't send email; 429 RATE_LIMITED past the daily cap. The `me` and `providers` queries are refreshed
 * after a 409, as one of them is out of date.
 */
export function useRequestEmailVerification() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async () => {
      const { error, response } = await api.POST('/api/auth/verify-email')
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onError: async (error) => {
      if (isApiError(error, 'CONFLICT')) {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: authKeys.me() }),
          queryClient.invalidateQueries({ queryKey: authKeys.providers() }),
        ])
      }
    },
  })
}

/**
 * FR-483, D-1.0.0-61: confirms a verification link's token (anonymous; 204). The token goes only into this request's
 * body: the mutation keeps no cache entry (`gcTime: 0`). 404 for an unknown token, 410 LINK_USED or LINK_EXPIRED.
 */
export function useConfirmEmailVerification() {
  const queryClient = useQueryClient()
  return useMutation({
    gcTime: 0,
    mutationFn: async (token: string) => {
      const { error, response } = await api.POST('/api/auth/verify-email/confirm', { body: { token } })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onSuccess: () => queryClient.invalidateQueries({ queryKey: authKeys.me() }),
  })
}
