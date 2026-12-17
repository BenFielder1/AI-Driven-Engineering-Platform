import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { toApiError } from '../../lib/errors'
import { projectKeys, unwrap } from '../projects/projects-api'

export type LlmConnections = Schemas['LlmConnectionsDto']
export type LlmCredential = Schemas['LlmCredentialDto']
export type LlmCredentialStatus = Schemas['LlmCredentialStatus']
export type AdminLlmPolicy = Schemas['AdminLlmPolicyDto']
export type LlmProviderOption = Schemas['LlmProviderDto']
export type LlmModel = Schemas['LlmModelDto']
export type LlmConnectionModels = Schemas['LlmConnectionModelsDto']
export type LlmConnectionModel = Schemas['LlmConnectionModelDto']
export type LlmModelPrice = Schemas['LlmModelPriceDto']

export { keyedProviders } from '../projects/llm-provider-labels'

export const connectionKeys = {
  all: ['me', 'connections'] as const,
  llm: () => [...connectionKeys.all, 'llm'] as const,
  /** GET /api/llm/providers (FR-158): under `all`, so a connection change refreshes it. */
  llmProviders: () => [...connectionKeys.all, 'llm-providers'] as const,
  /** GET /api/me/connections/llm/:id/models (FR-603): under `all`, so a connection change refreshes it. */
  llmModels: (id: string) => [...connectionKeys.all, 'llm', id, 'models'] as const,
  /** GET /api/me/connections/platforms (FR-142; Vercel connections included, FR-87). */
  platforms: () => [...connectionKeys.all, 'platforms'] as const,
  /** GET /api/me/connections/platforms/:id/resources?type= (FR-142 picker data). */
  platformResources: (id: string, type: string) => [...connectionKeys.all, 'platforms', id, 'resources', type] as const,
  adminLlmPolicy: () => ['admin', 'integrations', 'llm'] as const,
}

/** FR-78: the caller's LLM connections (no keys) and the keyless providers. */
export function useLlmConnections(enabled = true) {
  return useQuery({
    queryKey: connectionKeys.llm(),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/me/connections/llm', { signal })),
    enabled,
  })
}

/**
 * FR-158: the LLM providers enabled on this server, in server order, with whether the caller can use each (and why),
 * the caller's connections for it, its model catalog and default model.
 */
export function useLlmProviders(enabled = true) {
  return useQuery({
    queryKey: connectionKeys.llmProviders(),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/llm/providers', { signal })),
    enabled,
  })
}

/** FR-603: the API keeps a connection's model list for an hour, so the browser does too. */
export const LLM_MODELS_STALE_MS = 60 * 60 * 1000

/**
 * FR-603: the models one of the caller's connections can use (catalog models first, then the others by id), with
 * catalog details, price (`null`: cost unknown) and retirement flags. 409 CREDENTIAL_INVALID when the provider rejects
 * the key, 503 LLM_PROVIDER_UNAVAILABLE when it can't be reached. Off without a connection id.
 */
export function useLlmConnectionModels(connectionId: string | null | undefined) {
  const id = connectionId ?? ''
  return useQuery({
    queryKey: connectionKeys.llmModels(id),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/me/connections/llm/{id}/models', { params: { path: { id } }, signal })),
    enabled: id !== '',
    staleTime: LLM_MODELS_STALE_MS,
  })
}

/**
 * A connection change can change any project's binding (delete clears bindings; FR-79), so the project settings
 * caches are refreshed too.
 */
export function useInvalidateConnections() {
  const queryClient = useQueryClient()
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: connectionKeys.all }),
      queryClient.invalidateQueries({ queryKey: projectKeys.all }),
    ])
}

/**
 * FR-78: adds a key; the API checks it with the provider first (CREDENTIAL_INVALID → nothing saved). The variables
 * carry the plaintext key, so the mutation is garbage-collected as soon as it has no observer (`gcTime: 0`): callers
 * `reset()` it after every outcome, which drops it from the MutationCache. Use the same pattern for any secret
 * (platform tokens, FR-142, and deployment env values, FR-88).
 */
export function useCreateLlmConnection() {
  const invalidate = useInvalidateConnections()
  return useMutation({
    gcTime: 0,
    mutationFn: async (body: Schemas['CreateLlmCredentialRequest']) =>
      unwrap(await api.POST('/api/me/connections/llm', { body })),
    onSuccess: invalidate,
  })
}

export function useRenameLlmConnection() {
  const invalidate = useInvalidateConnections()
  return useMutation({
    mutationFn: async ({ id, label }: { id: string; label: string }) =>
      unwrap(await api.PATCH('/api/me/connections/llm/{id}', { params: { path: { id } }, body: { label } })),
    onSuccess: invalidate,
  })
}

/** FR-78/FR-79: deletes a connection; the projects it was bound to lose their binding. */
export function useDeleteLlmConnection() {
  const invalidate = useInvalidateConnections()
  return useMutation({
    mutationFn: async (id: string) => {
      const { error, response } = await api.DELETE('/api/me/connections/llm/{id}', { params: { path: { id } } })
      if (!response.ok) {
        throw toApiError(error, response)
      }
    },
    onSettled: invalidate,
  })
}

/** FR-78: re-checks a key with the provider (status valid/invalid; 502 when unreachable, status unchanged). */
export function useTestLlmConnection() {
  const invalidate = useInvalidateConnections()
  return useMutation({
    mutationFn: async (id: string) =>
      unwrap(await api.POST('/api/me/connections/llm/{id}/test', { params: { path: { id } } })),
    onSettled: invalidate,
  })
}

/** Admin → Integrations: the system-key policy (read-only, set in configuration). */
export function useAdminLlmPolicy() {
  return useQuery({
    queryKey: connectionKeys.adminLlmPolicy(),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/admin/integrations/llm', { signal })),
  })
}
