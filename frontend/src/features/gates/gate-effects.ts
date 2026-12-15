import type { GateConsequence } from '../../components/shared/gate-card'
import { escalationOptionsFor, phaseLabels } from '../projects/labels'
import type { Gate } from './gates-api'

/** What approving each non-escalation gate does (SPEC §4.2). */
export const approveEffect: Record<Exclude<Gate['type'], 'escalation'>, string> = {
  spec_approval: `The project moves to ${phaseLabels.planning}.`,
  plan_approval: `The project moves to ${phaseLabels.execution}.`,
  pre_release: `The project moves to ${phaseLabels.release} and the release starts.`,
}

/** What rejecting does (FR-13, §4.2: the producing agent re-runs with the comment as feedback). */
export const rejectEffect: Record<Exclude<Gate['type'], 'escalation'>, string> = {
  spec_approval: 'The phase stays the same and the Spec generator runs again with your comment as feedback.',
  plan_approval: 'The phase stays the same and the Plan generator runs again with your comment as feedback.',
  pre_release: 'The phase stays the same and the release doesn’t start.',
}

/**
 * FR-567: what each choice on a Build project gate does, from the lifecycle's rules (`Tevrin.Domain` `GateRules`): a
 * stage gate's Approve moves the phase and Reject keeps it (spec and plan gates re-run their generator); an escalation
 * is decided with Continue, Roll back or Accept (a blocked step's escalation offers only Continue and Roll back). Each
 * sentence starts with the choice, as the engine gates' do.
 */
export function buildGateConsequences(gate: Pick<Gate, 'type' | 'escalationReason'>): GateConsequence[] {
  if (gate.type === 'escalation') {
    return escalationOptionsFor(gate.escalationReason ?? undefined).map((o) => ({ action: o.label, text: `${o.label}: ${o.description}` }))
  }
  return [
    { action: 'Approve', text: `Approve: ${approveEffect[gate.type]}` },
    { action: 'Reject', text: `Reject: ${rejectEffect[gate.type]}` },
  ]
}
