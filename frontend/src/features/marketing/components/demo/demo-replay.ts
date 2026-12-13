import { demoStages, demoSteps, GATE_STEP_INDEX, type DemoArtefactKey, type DemoTimelineEntry } from '../../content/demo-run'

/**
 * FR-561: the sample run's replay as a pure reducer. It starts at step 0 (the run started), advances one step on Next
 * step or each Play tick, stops at the gate until the visitor approves (Reject only shows what the definition does), and
 * ends at the last step (the run done).
 */
export type Decision = 'pending' | 'rejected' | 'approved'

export interface ReplayState {
  step: number
  playing: boolean
  decision: Decision
}

export type ReplayAction = { type: 'play' } | { type: 'pause' } | { type: 'next' } | { type: 'approve' } | { type: 'reject' } | { type: 'restart' }

export const LAST_STEP = demoSteps.length - 1

export const initialReplay: ReplayState = { step: 0, playing: false, decision: 'pending' }

export const atGate = (s: ReplayState) => s.step === GATE_STEP_INDEX && s.decision !== 'approved'
export const atEnd = (s: ReplayState) => s.step >= LAST_STEP
export const canAdvance = (s: ReplayState) => !atEnd(s) && !atGate(s)

function advance(s: ReplayState): ReplayState {
  if (!canAdvance(s)) {
    return { ...s, playing: false }
  }
  const step = s.step + 1
  const stops = step === LAST_STEP || (step === GATE_STEP_INDEX && s.decision !== 'approved')
  return { ...s, step, playing: s.playing && !stops }
}

export function replayReducer(state: ReplayState, action: ReplayAction): ReplayState {
  switch (action.type) {
    case 'play':
      return canAdvance(state) ? { ...state, playing: true } : state
    case 'pause':
      return { ...state, playing: false }
    case 'next':
      return advance(state)
    case 'approve':
      return atGate(state) ? { step: state.step + 1, decision: 'approved', playing: true } : state
    case 'reject':
      return atGate(state) ? { ...state, decision: 'rejected', playing: false } : state
    case 'restart':
      return initialReplay
  }
}

export type StageView = 'pending' | 'running' | 'waiting' | 'done' | 'approved'

/** Each stage's state at a step: done (approved for the gate), the current one running or waiting, the rest pending. */
export function stageViews(step: number): StageView[] {
  const current = demoSteps[step]
  return demoStages.map((stage, i): StageView => {
    if (current && i < current.completed) {
      return stage.kind === 'gate' ? 'approved' : 'done'
    }
    if (current?.current === stage.id) {
      return stage.kind === 'gate' ? 'waiting' : 'running'
    }
    return 'pending'
  })
}

/** The timeline up to and including a step, oldest first. */
export function timelineAt(step: number): DemoTimelineEntry[] {
  return demoSteps.slice(0, step + 1).flatMap((s) => s.entries)
}

/** The artefacts made up to a step, in the order they were made (each once). */
export function artefactsAt(step: number): DemoArtefactKey[] {
  const keys: DemoArtefactKey[] = []
  for (const entry of timelineAt(step)) {
    if (entry.artefact && !keys.includes(entry.artefact)) {
      keys.push(entry.artefact)
    }
  }
  return keys
}
