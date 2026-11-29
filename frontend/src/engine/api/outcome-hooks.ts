import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'

import { api } from '../../api/client'
import { unwrap } from './hooks'
import { engineKeys } from './keys'

/** FR-374: the note's limit (the API answers 400 VALIDATION above it). */
export const OUTCOME_NOTE_MAX = 2000

/** FR-353, FR-374: the run's outcome scores, oldest first (declared ones carry `declared` and `supersededAt`). */
export function useRunOutcomes(runId: string) {
  return useQuery({
    queryKey: engineKeys.outcomes(runId),
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/pipeline-runs/{runId}/outcomes', { params: { path: { runId } }, signal })),
  })
}

export interface RecordOutcomeVariables {
  metric: string
  value: number
  /** An ISO date-time; the request time when absent. */
  observedAt: string | null
  note: string | null
}

/**
 * FR-374, FR-375: record a declared metric (Contributor); the engine resolves the target and prediction and supersedes
 * the run's earlier score for it. Errors: 400 VALIDATION, 403 FORBIDDEN, 404 NOT_FOUND, 409 OUTCOME_TARGET_MISSING or
 * CONFLICT. The scores refetch either way.
 */
export function useRecordOutcome(runId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ metric, value, observedAt, note }: RecordOutcomeVariables) =>
      unwrap(
        await api.POST('/api/pipeline-runs/{runId}/outcomes', {
          params: { path: { runId } },
          body: { metric, value, ...(observedAt ? { observedAt } : {}), ...(note ? { note } : {}) },
        }),
      ),
    onSettled: () => queryClient.invalidateQueries({ queryKey: engineKeys.outcomes(runId) }),
  })
}
