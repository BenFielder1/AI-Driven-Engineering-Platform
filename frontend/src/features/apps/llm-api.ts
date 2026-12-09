import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../api/client'
import { unwrap } from '../projects/projects-api'
import { appKeys } from './apps-api'

/** FR-497: the app's LLM binding (the connection's label and last 4 characters, never its key) and whether runs can start. */
export type AppLlmBinding = Schemas['AppLlmBindingDto']
export type SetAppLlmBindingRequest = Schemas['SetAppLlmBindingRequest']

export const appLlmKeys = {
  binding: (appId: string) => [...appKeys.detail(appId), 'llm'] as const,
}

/** FR-497, §4.115: GET /api/apps/{appId}/llm (owner). */
export function useAppLlmBinding(appId: string) {
  return useQuery({
    queryKey: appLlmKeys.binding(appId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/apps/{appId}/llm', { params: { path: { appId } }, signal })),
  })
}

/**
 * FR-497: PUT /api/apps/{appId}/llm sets the provider, model and (Anthropic, OpenAI) one of the owner's connections;
 * all three `null` clears it. The answer replaces the cached binding.
 */
export function useSetAppLlmBinding(appId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (body: SetAppLlmBindingRequest) =>
      unwrap(await api.PUT('/api/apps/{appId}/llm', { params: { path: { appId } }, body })),
    onSuccess: (saved) => {
      queryClient.setQueryData(appLlmKeys.binding(appId), saved)
    },
  })
}
