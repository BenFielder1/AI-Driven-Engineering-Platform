import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api, type Schemas } from '../../../api/client'
import { unwrap } from '../../../engine/api/hooks'
import { invalidatePackQueries, packKeys } from '../pack-api'

export type PackPage = Schemas['PackPageDto']
export type PackSource = Schemas['PackSourceDto']
export type PackCopy = Schemas['PackCopyDto']
export type PackDifference = Schemas['PackComponentDifferenceDto']
export type PackBuiltIn = Schemas['PackBuiltInDto']
export type PackPageRule = Schemas['PackPageRuleDto']
export type PackPageTool = Schemas['PackPageToolDto']
export type PackPageSecret = Schemas['PackPageSecretDto']
export type PackPageArtifact = Schemas['PackPageArtifactDto']
export type PackPageGate = Schemas['PackPageGateDto']
export type PackPagePipeline = Schemas['PackPagePipelineDto']
export type PackRoleCard = Schemas['PackRoleCardDto']
export type PackUpdatedMessage = Schemas['PackUpdatedMessage']

/** FR-624: the wire values of `source`. */
export const packSources = { own: 'own', official: 'official', copy: 'copy' } as const satisfies Record<string, PackSource>

/**
 * FR-626: the Pack page for any engine project's pack (its own, an official pack it follows, or its copy of one), from
 * its current content. Viewers read it; a Build project is 409 PROJECT_KIND_MISMATCH.
 */
export function usePackSummary(projectId: string, { enabled = true }: { enabled?: boolean } = {}) {
  return useQuery({
    enabled,
    queryKey: packKeys.summary(projectId),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/engine-projects/{id}/pack/summary', { params: { path: { id: projectId } }, signal })),
  })
}

/**
 * FR-624, D-1.1.0-41: discard a copy's changes and follow the official pack again (Owner). Sends the summary's `version`;
 * a copy edited since is 409 CONFLICT. Answers the summary as it is now, which replaces the cached one; everything
 * else about the pack refreshes.
 */
export function useDiscardPackChanges(projectId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async (version: number) =>
      unwrap(await api.POST('/api/engine-projects/{id}/pack/discard-changes', { params: { path: { id: projectId } }, body: { version } })),
    onSuccess: (page) => {
      queryClient.setQueryData(packKeys.summary(projectId), page)
      return invalidatePackQueries(queryClient, projectId)
    },
  })
}

/** FR-622: every official pack's built-ins (the parts still written in C#). The list changes only with a release. */
export function usePackBuiltIns() {
  return useQuery({
    queryKey: ['pack-built-ins'] as const,
    staleTime: Infinity,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/packs/built-ins', { signal })),
  })
}

/**
 * FR-622: the built-ins a pipeline's YAML names (as a stage's `handler:` or in its `guards`), in the list's order. A
 * name counts only as a whole word, so `coach.velocity` doesn't match `coach.velocity-load-rules`.
 */
export function builtInsIn(yaml: string, builtIns: readonly PackBuiltIn[]): PackBuiltIn[] {
  const named = (name: string) => new RegExp(`(^|[\\s\\[,:'"])${name.replace(/[.*+?^${}()|[\]\\-]/g, '\\$&')}($|[\\s\\],'"#])`, 'm').test(yaml)
  return builtIns.filter((b) => named(b.name))
}
