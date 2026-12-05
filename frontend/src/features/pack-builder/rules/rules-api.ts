import { useMutation, useQuery } from '@tanstack/react-query'

import { api, type Schemas } from '../../../api/client'
import { unwrap } from '../../../engine/api/hooks'
import type { RuleType } from '../pack-api'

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
