import type { Schemas } from '../api/client'

/**
 * FR-565, SPEC §4.127: the one status vocabulary. Every run, stage, graph node, agent run, gate and Build execution
 * status the app shows comes from here, so the run graph, stage table, timeline, run lists, the gate inbox, Home,
 * notifications and badges say the same thing. `engine/labels.ts` and `LIFECYCLE_STATUS_STYLES` derive from it.
 *
 * "Can act" means the viewer's role may decide that gate or supply that input (as the gate inbox computes). Only then
 * does a waiting state read "Waiting for you" in the `filled` style (the signal colour with a hand icon); otherwise it
 * reads "Waiting for approval", "Waiting for input" or "Waiting for a decision" in the neutral style. Callers that
 * don't know what the viewer may do pass `canAct: false`.
 */

/** How a status is drawn: `filled` is only for "Waiting for you"; the others are the FR-205 badge tones. */
export type StatusStyle = 'filled' | 'info' | 'success' | 'warning' | 'destructive' | 'neutral'

export interface Status {
  word: string
  style: StatusStyle
  /** The dot pulses (Running only); the pulse stops under prefers-reduced-motion. */
  pulse: boolean
}

export type EngineRunStatus = Schemas['PipelineRunDto']['status']
export type StageStatus = Schemas['PipelineStageDto']['state']
/** FR-450: a run-graph node's state: the stage states plus failed and vetoed, read from the run. */
export type GraphNodeStatus = StageStatus | 'failed' | 'vetoed'
export type AgentRunStatus = Schemas['AgentRunStatus']
/** Engine gates (`PipelineGateDto`) and Build gates (`GateDto`) share these four values. */
export type GateStatus = Schemas['GateStatus']
export type ExecutionStatus = Schemas['ExecutionRunStatus']
/** §4.31: the lifecycle statuses with a fixed look. */
export type LifecycleStatus = 'locked' | 'in_review' | 'approved' | 'failed' | 'running'

const plain = (word: string, style: Exclude<StatusStyle, 'filled'>): Status => ({ word, style, pulse: false })
const running: Status = { word: 'Running', style: 'info', pulse: true }
const done = plain('Done', 'success')
const failed = plain('Failed', 'destructive')
const cancelled = plain('Cancelled', 'neutral')

/** "Waiting for you" (filled) when the viewer can act, else the neutral word for what the item waits on. */
export const WAITING_FOR_YOU = 'Waiting for you'
function waiting(canAct: boolean, otherwise: string): Status {
  return canAct ? { word: WAITING_FOR_YOU, style: 'filled', pulse: false } : plain(otherwise, 'neutral')
}

/** §4.127 Engine run. */
export function engineRunStatus(status: EngineRunStatus, canAct = false): Status {
  switch (status) {
    case 'active':
    case 'running':
      return running
    case 'waiting_on_gate':
      return waiting(canAct, 'Waiting for approval')
    case 'waiting_on_input':
      return waiting(canAct, 'Waiting for input')
    case 'completed':
      return done
    case 'failed':
      return failed
    case 'cancelled':
      return cancelled
  }
}

/** §4.127 Stage / graph node (a stage's state, or a run-graph node's, which adds failed and vetoed). */
export function stageStatus(state: GraphNodeStatus): Status {
  switch (state) {
    case 'pending':
      return plain('Not started', 'neutral')
    case 'active':
      return running
    case 'completed':
      return done
    case 'skipped':
      return plain('Skipped', 'neutral')
    case 'failed':
      return failed
    case 'vetoed':
      return plain('Stopped by a rule', 'destructive')
  }
}

/** §4.127 Agent run (engine and Build agent runs). */
export function agentRunStatus(status: AgentRunStatus): Status {
  switch (status) {
    case 'queued':
      return plain('Queued', 'neutral')
    case 'running':
      return running
    case 'succeeded':
      return done
    case 'failed':
      return failed
    case 'cancelled':
      return cancelled
  }
}

/** §4.127 Gate (engine and Build gates). */
export function gateStatus(status: GateStatus, canAct = false): Status {
  switch (status) {
    case 'pending':
      return waiting(canAct, 'Waiting for approval')
    case 'approved':
      return plain('Approved', 'success')
    case 'rejected':
      return plain('Rejected', 'destructive')
    case 'cancelled':
      return cancelled
  }
}

/** §4.127 Build execution; `blocked` is a step waiting on its escalation gate. */
export function executionStatus(status: ExecutionStatus, canAct = false): Status {
  switch (status) {
    case 'idle':
      return plain('Not started', 'neutral')
    case 'running':
      return running
    case 'paused':
      return plain('Paused', 'warning')
    case 'completed':
      return done
    case 'blocked':
      return waiting(canAct, 'Waiting for a decision')
  }
}

/** §4.127 "Not changed": §4.31's Locked stays; In review waits on a decision, by the same "can act" rule. */
export function lifecycleStatus(status: LifecycleStatus, canAct = false): Status {
  switch (status) {
    case 'locked':
      return plain('Locked', 'neutral')
    case 'in_review':
      return waiting(canAct, 'Waiting for approval')
    case 'approved':
      return plain('Approved', 'success')
    case 'failed':
      return failed
    case 'running':
      return running
  }
}
