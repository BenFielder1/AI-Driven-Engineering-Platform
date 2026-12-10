import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../../api/client'
import { unwrap } from '../../../engine/api/hooks'
import { toApiError } from '../../../lib/errors'
import { packKeys } from '../pack-api'

export type PackSecret = Schemas['PackSecretDto']
export type ToolTestResult = Schemas['PackToolTestResultDto']

const secretsKey = (projectId: string) => [...packKeys.all(projectId), 'secrets'] as const

/**
 * FR-455: the pack's secrets, and the names its tools use without a value. Never a value: an Owner gets each value's
 * last 4 characters, everyone else only whether one is set.
 */
export function usePackSecrets(projectId: string) {
  return useQuery({
    queryKey: secretsKey(projectId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/engine-projects/{id}/pack/secrets', { params: { path: { id: projectId } }, signal })),
  })
}

/** A secret change refreshes the pack (its counts and secrets). */
function useRefreshSecrets(projectId: string) {
  const queryClient = useQueryClient()
  return () => queryClient.invalidateQueries({ queryKey: packKeys.all(projectId) })
}

/**
 * FR-455: set or replace a secret's value (Owner, browser session). The value goes out once and is never read back; the
 * answer carries only its last 4 characters.
 */
export function useSetPackSecret(projectId: string) {
  const refresh = useRefreshSecrets(projectId)
  return useMutation({
    mutationFn: async ({ name, value, description }: { name: string; value: string; description: string | null }) =>
      unwrap(await api.PUT('/api/engine-projects/{id}/pack/secrets/{name}', { params: { path: { id: projectId, name } }, body: { value, description } })),
    onSuccess: refresh,
  })
}

/**
 * FR-455, §4.122: the hosts a secret's value may be sent to (Owner). The list replaces the confirmed hosts: add a host to
 * confirm it, leave one out to stop sending the value there.
 */
export function useConfirmSecretHosts(projectId: string) {
  const refresh = useRefreshSecrets(projectId)
  return useMutation({
    mutationFn: async ({ name, confirmedHosts }: { name: string; confirmedHosts: string[] }) =>
      unwrap(
        await api.PATCH('/api/engine-projects/{id}/pack/secrets/{name}', {
          params: { path: { id: projectId, name } },
          body: { description: null, providedBy: null, confirmedHosts },
        }),
      ),
    onSuccess: refresh,
  })
}

/**
 * FR-522: a secret's description and who provides its value (`publisher`, `either` or `consumer`; Owner). A data
 * source's `base` secret must stay the publisher's: 409 CONFLICT naming the data sources. Both are in the snapshot, so
 * a change takes effect in the next published version.
 */
export function useUpdateSecretProvider(projectId: string) {
  const refresh = useRefreshSecrets(projectId)
  return useMutation({
    mutationFn: async ({ name, description, providedBy }: { name: string; description: string; providedBy: Schemas['PackSecretProvider'] }) =>
      unwrap(
        await api.PATCH('/api/engine-projects/{id}/pack/secrets/{name}', {
          params: { path: { id: projectId, name } },
          body: { description, providedBy },
        }),
      ),
    onSuccess: refresh,
  })
}

/** FR-455: remove a secret and its value (Owner). Tools that name it keep the name, with no value. */
export function useDeletePackSecret(projectId: string) {
  const refresh = useRefreshSecrets(projectId)
  return useMutation({
    mutationFn: async (name: string) => {
      const result = await api.DELETE('/api/engine-projects/{id}/pack/secrets/{name}', { params: { path: { id: projectId, name } } })
      if (result.error !== undefined) {
        throw toApiError(result.error, result.response)
      }
    },
    onSuccess: refresh,
  })
}

/**
 * FR-457: one test call of the saved tool with sample arguments (Contributor+). A destructive tool needs `confirm`.
 * 400 TOOL_CALL_BLOCKED, 400 VALIDATION (arguments) and 429 RATE_LIMITED throw; any response, of any status, is the result.
 */
export function useTestPackTool(projectId: string, key: string) {
  return useMutation({
    mutationFn: async ({ args, confirm }: { args: unknown; confirm: boolean }) =>
      unwrap(
        await api.POST('/api/engine-projects/{id}/pack/tools/{key}/test', {
          params: { path: { id: projectId, key } },
          body: { arguments: args, confirm },
        }),
      ),
  })
}
