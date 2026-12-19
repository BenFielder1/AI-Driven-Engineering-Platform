import type { Schemas } from '../../api/client'
import { isUnfinished } from '../runs/run-format'
import { useRunScope, useRuns } from '../runs/runs-api'

/**
 * Whether one of the agent's newest runs (for the release version on screen) is queued or running, i.e. its artifact
 * draft is on its way. Shares `StageRuns`' query, so it costs no extra request.
 */
export function useProducingRunActive(agent: Schemas['AgentKind']): boolean {
  const runs = useRuns(useRunScope(), agent, 1)
  return runs.data?.items.some(isUnfinished) ?? false
}
