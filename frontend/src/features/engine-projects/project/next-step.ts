import type { PipelineRun } from '../../../engine/api/types'

/** FR-446 Overview: what the project's next step is, from its runs (newest first, as the API lists them). */
export type NextStep =
  | { kind: 'start'; latest: PipelineRun | null }
  | { kind: 'gate' | 'input' | 'running'; run: PipelineRun }

/**
 * A run waiting on a gate comes first (someone has to decide it), then one waiting on input, then one still running.
 * Otherwise (no runs, or every run finished) the next step is to start a run.
 */
export function nextStep(runs: readonly PipelineRun[]): NextStep {
  const gate = runs.find((r) => r.status === 'waiting_on_gate')
  if (gate) {
    return { kind: 'gate', run: gate }
  }
  const input = runs.find((r) => r.status === 'waiting_on_input')
  if (input) {
    return { kind: 'input', run: input }
  }
  const running = runs.find((r) => r.status === 'active' || r.status === 'running')
  if (running) {
    return { kind: 'running', run: running }
  }
  return { kind: 'start', latest: runs[0] ?? null }
}

/** The Overview lists this many of the newest runs. */
export const LATEST_RUNS = 5
