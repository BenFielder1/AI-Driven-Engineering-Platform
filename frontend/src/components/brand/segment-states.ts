/**
 * FR-553, SPEC §4.126: the segment indicator's state, a pure function of a run's progress and its §4.127 run word.
 * Segments are numbered 0 to 5 clockwise from the top-right one (the signal segment of FR-551).
 */
import type { RunFavicon, SegmentState } from '../brand-geometry'

export type { SegmentState }

/** The §4.127 words for an engine run. */
export type RunWord =
  | 'Running'
  | 'Waiting for you'
  | 'Waiting for approval'
  | 'Waiting for input'
  | 'Done'
  | 'Failed'
  | 'Cancelled'

export type IndicatorState =
  /** Unknown progress: one signal segment stepping clockwise. */
  | { kind: 'indeterminate' }
  /** Six segment states; `pulse` is true when the current segment pulses (Running), false when it is steady. */
  | { kind: 'segments'; segments: readonly SegmentState[]; pulse: boolean }

const SEGMENTS = 6

const WAITING: ReadonlySet<RunWord> = new Set(['Waiting for you', 'Waiting for approval', 'Waiting for input'])

/**
 * §4.126. `n` is the number of stage nodes in the run's definition graph (not start or end), or undefined while it is
 * not loaded; `c` the number of its stages completed or skipped (capped at `n`).
 * - Unknown progress (`n` 0 or not loaded): the indeterminate loader.
 * - Done: all six segments done.
 * - Otherwise `k = min(floor(6c / n), 5)`: segments 0 to k−1 done, k current, the rest pending; Failed makes k failed,
 *   Cancelled leaves no current segment. The current segment pulses while Running and is steady while waiting.
 */
export function segmentStates(n: number | undefined, c: number, word: RunWord): IndicatorState {
  if (n === undefined || !Number.isFinite(n) || n <= 0) {
    return { kind: 'indeterminate' }
  }
  if (word === 'Done') {
    return { kind: 'segments', segments: Array<SegmentState>(SEGMENTS).fill('done'), pulse: false }
  }
  const completed = Math.max(0, Math.min(c, n))
  const k = Math.min(Math.floor((SEGMENTS * completed) / n), SEGMENTS - 1)
  const at: SegmentState = word === 'Failed' ? 'failed' : word === 'Cancelled' ? 'pending' : 'current'
  const segments = Array.from({ length: SEGMENTS }, (_, i): SegmentState => (i < k ? 'done' : i === k ? at : 'pending'))
  return { kind: 'segments', segments, pulse: word === 'Running' }
}

/** Whether the run word is one of the three waiting words (the current segment is steady: the pause is the gate). */
export const isWaiting = (word: RunWord) => WAITING.has(word)

/**
 * The indicator's accessible name, e.g. "Run 3 of 8 stages done, waiting for you". Unknown progress names the run word
 * only ("Run running" reads badly, so it is "Run in progress").
 */
export function indicatorLabel(n: number | undefined, c: number, word: RunWord): string {
  if (n === undefined || !Number.isFinite(n) || n <= 0) {
    return word === 'Running' ? 'Run in progress' : `Run ${word.toLowerCase()}`
  }
  const completed = Math.max(0, Math.min(c, n))
  const stages = `${String(completed)} of ${String(n)} ${n === 1 ? 'stage' : 'stages'} done`
  return word === 'Done' ? `Run done, ${stages}` : `Run ${stages}, ${word.toLowerCase()}`
}

/** §4.126: the tab's icon for a run word. Cancelled is the default icon, as is leaving the page. */
export function runFaviconFor(word: RunWord): RunFavicon {
  switch (word) {
    case 'Waiting for you':
      return 'waiting'
    case 'Running':
    case 'Waiting for approval':
    case 'Waiting for input':
      return 'running'
    case 'Failed':
      return 'failed'
    case 'Done':
      return 'done'
    case 'Cancelled':
      return 'default'
  }
}
