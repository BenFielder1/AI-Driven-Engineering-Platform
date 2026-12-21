import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query'

import { api, type Schemas } from '../../../api/client'
import { unwrap } from '../../../engine/api/hooks'
import type { RuleType } from '../pack-api'
import { useDebounced } from '../pipelines/pipeline-hooks'

export type RuleTestResult = Schemas['PackRuleTestResultDto']
export type RuleTraceEntry = Schemas['RuleTraceEntryDto']

/** FR-520: the check kinds, functions and list macros. They can't change while the API runs, so they load once. */
export function useRuleCatalogue() {
  return useQuery({
    queryKey: ['rules', 'catalogue'] as const,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/rules/catalogue', { signal })),
    staleTime: Infinity,
    gcTime: Infinity,
  })
}

/** What a rule test runs on: one of the rule's saved examples, or sample inputs (a JSON object by input name). */
export type RuleTestSample = { example: string } | { inputs: unknown }

/**
 * FR-514: `POST …/pack/rules/{key}/test` (Contributor+): runs the definition in the editor (`definition`, saved or not)
 * on a saved example or sample inputs. Definition problems come back as `diagnostics`; 400 VALIDATION (inputs that aren't
 * an object, an unknown example) and 429 RATE_LIMITED throw.
 */
export function useTestPackRule(projectId: string, key: string) {
  return useMutation({
    mutationFn: async ({ sample, type, definition }: { sample: RuleTestSample; type: RuleType; definition: unknown }) =>
      unwrap(
        await api.POST('/api/engine-projects/{id}/pack/rules/{key}/test', {
          params: { path: { id: projectId, key } },
          body: {
            example: 'example' in sample ? sample.example : null,
            inputs: 'inputs' in sample ? sample.inputs : null,
            type,
            definition,
          },
        }),
      ),
  })
}

/** FR-618: what a template rule's live preview renders: the definition in the editor on some inputs. */
export interface RenderPreviewRequest {
  definition: Record<string, unknown>
  inputs: Record<string, unknown>
}

/** FR-618: the preview waits this long after the last change, so typing sends one request (the API allows 60 a minute). */
export const PREVIEW_MS = 600

/** FR-618: what the preview is asked for: the rule's key, the request (null while it can't be sent) and why not. */
export interface RenderPreviewInput {
  key: string
  request: RenderPreviewRequest | null
  problem: string | null
}

/**
 * FR-618: the live preview of a template rule: `POST …/pack/rules/{key}/test` with `type: render`, the unsaved definition
 * and the example's inputs. The key, the request and its problem settle together (typing a new rule's key sends one
 * request, not one per character); a newer request replaces an older one (cancelled through its signal), and the last
 * document stays shown while the next is built. `waiting` is true while a change hasn't settled yet.
 */
export function useRenderPreview(projectId: string, input: RenderPreviewInput) {
  const settled = useDebounced(input, PREVIEW_MS)
  const { key, request } = settled
  const query = useQuery({
    queryKey: ['rules', 'render-preview', projectId, key, request] as const,
    queryFn: async ({ signal }) =>
      unwrap(
        await api.POST('/api/engine-projects/{id}/pack/rules/{key}/test', {
          params: { path: { id: projectId, key } },
          body: { example: null, inputs: request?.inputs ?? {}, type: 'render', definition: request?.definition ?? null },
          signal,
        }),
      ),
    enabled: request !== null && key !== '',
    placeholderData: keepPreviousData,
    staleTime: 60_000,
    gcTime: 60_000,
    retry: false,
  })
  return { query, settled, waiting: JSON.stringify(settled) !== JSON.stringify(input) }
}
