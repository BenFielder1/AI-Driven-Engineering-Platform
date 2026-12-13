import { describe, expect, it } from 'vitest'

import { indicatorLabel, runFaviconFor, segmentStates, type RunWord, type SegmentState } from './segment-states'

/** Segment ranges as §4.126 writes them ("0–4", "5", "—") to an index list. */
function range(text: string): number[] {
  if (text === '—') {
    return []
  }
  const [from = '', to = from] = text.split('–')
  const out: number[] = []
  for (let i = Number(from); i <= Number(to); i++) {
    out.push(i)
  }
  return out
}

/** The §4.126 worked examples, verbatim: n, c, run word, done, current, failed, pending. */
const TABLE: readonly (readonly [number, number, RunWord, string, string, string, string, boolean | null])[] = [
  [8, 0, 'Running', '—', '0', '—', '1–5', true],
  [8, 3, 'Running', '0–1', '2', '—', '3–5', true],
  [8, 7, 'Waiting for you', '0–4', '5', '—', '—', false], // 5 (steady)
  [3, 2, 'Running', '0–3', '4', '—', '5', true],
  [8, 8, 'Running', '0–4', '5', '—', '—', true], // a loop re-entered a stage
  [8, 3, 'Failed', '0–1', '—', '2', '3–5', null],
  [8, 3, 'Cancelled', '0–1', '—', '—', '2–5', null],
  [5, 5, 'Done', '0–5', '—', '—', '—', null],
]

describe('FR-553 / §4.126: segment indicator states', () => {
  for (const [n, c, word, done, current, failed, pending, pulse] of TABLE) {
    it(`FR553_${String(n)}_${String(c)}_${word.replace(/ /g, '_')}: done ${done}, current ${current}, failed ${failed}, pending ${pending}`, () => {
      const state = segmentStates(n, c, word)
      expect(state.kind).toBe('segments')
      if (state.kind !== 'segments') {
        return
      }
      const expected: SegmentState[] = Array<SegmentState>(6)
      for (const i of range(done)) expected[i] = 'done'
      for (const i of range(current)) expected[i] = 'current'
      for (const i of range(failed)) expected[i] = 'failed'
      for (const i of range(pending)) expected[i] = 'pending'
      expect(state.segments).toEqual(expected)
      if (pulse !== null) {
        // Current pulses while Running; steady while waiting (the pause is the gate).
        expect(state.pulse).toBe(pulse)
      }
    })
  }

  it('FR553_0_0_Running: unknown progress (n = 0 or not loaded) is the indeterminate loader', () => {
    expect(segmentStates(0, 0, 'Running')).toEqual({ kind: 'indeterminate' })
    expect(segmentStates(undefined, 0, 'Running')).toEqual({ kind: 'indeterminate' })
  })

  it('FR553_waiting_steady: every waiting word leaves the current segment steady; c is capped at n', () => {
    for (const word of ['Waiting for you', 'Waiting for approval', 'Waiting for input'] as const) {
      const state = segmentStates(8, 3, word)
      expect(state).toMatchObject({ kind: 'segments', pulse: false })
    }
    expect(segmentStates(4, 9, 'Running')).toEqual(segmentStates(4, 4, 'Running'))
  })

  it('FR553_label: the accessible name says the progress and the run word', () => {
    expect(indicatorLabel(8, 3, 'Waiting for you')).toBe('Run 3 of 8 stages done, waiting for you')
    expect(indicatorLabel(8, 0, 'Running')).toBe('Run 0 of 8 stages done, running')
    expect(indicatorLabel(1, 0, 'Failed')).toBe('Run 0 of 1 stage done, failed')
    expect(indicatorLabel(5, 5, 'Done')).toBe('Run done, 5 of 5 stages done')
    expect(indicatorLabel(0, 0, 'Running')).toBe('Run in progress')
  })

  it('FR553_tab_icon: the §4.126 tab icons for each run word', () => {
    expect(runFaviconFor('Waiting for you')).toBe('waiting')
    expect(runFaviconFor('Running')).toBe('running')
    expect(runFaviconFor('Waiting for approval')).toBe('running')
    expect(runFaviconFor('Waiting for input')).toBe('running')
    expect(runFaviconFor('Failed')).toBe('failed')
    expect(runFaviconFor('Done')).toBe('done')
    expect(runFaviconFor('Cancelled')).toBe('default')
  })
})
