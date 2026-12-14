import type { GateConsequence } from '../../components/shared/gate-card'
import { useDefinitionGraph } from '../api/hooks'
import type { RunGate } from '../api/types'
import type { GateDecisionCopy } from './gate-decision'
import { gateConsequences } from './gate-consequences'

/**
 * FR-567: a gate card's consequences. A host that owns the gate's rules (the SDLC's lifecycle, through `copy`) words
 * them; otherwise they come from the definition graph of the run's pinned definition (null while it loads).
 */
export function useGateConsequences(
  gate: RunGate,
  pipelineId: string | undefined,
  hash: string | undefined,
  copy?: GateDecisionCopy,
): GateConsequence[] | null {
  const hostWords = Boolean(copy?.approveEffect && copy.rejectEffect)
  const graph = useDefinitionGraph(hostWords ? undefined : pipelineId, hostWords ? undefined : hash)
  if (copy?.approveEffect && copy.rejectEffect) {
    return [
      { action: 'Approve', text: `Approve: ${copy.approveEffect}` },
      { action: 'Reject', text: `Reject: ${copy.rejectEffect}` },
    ]
  }
  return gateConsequences(gate, graph.data)
}
