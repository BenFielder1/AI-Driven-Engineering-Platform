import { render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { LoadingState } from '../ui/states'
import { SegmentIndicator, SegmentLoader } from './segment-indicator'
import type { RunWord, SegmentState } from './segment-states'

afterEach(() => {
  document.documentElement.className = ''
})

const states = (container: HTMLElement) =>
  [...container.querySelectorAll('[data-part="segments"] path')].map((p) => p.getAttribute('data-state'))

/** §4.126 segment ranges ("0–4", "5", "—") as indices. */
function range(text: string): number[] {
  if (text === '—') {
    return []
  }
  const [from = '', to = from] = text.split('–')
  return Array.from({ length: Number(to) - Number(from) + 1 }, (_, i) => Number(from) + i)
}

/** The §4.126 worked examples, verbatim: n, c, run word, done, current, failed, pending. */
const TABLE: readonly (readonly [number, number, RunWord, string, string, string, string])[] = [
  [8, 0, 'Running', '—', '0', '—', '1–5'],
  [8, 3, 'Running', '0–1', '2', '—', '3–5'],
  [8, 7, 'Waiting for you', '0–4', '5', '—', '—'],
  [3, 2, 'Running', '0–3', '4', '—', '5'],
  [8, 8, 'Running', '0–4', '5', '—', '—'],
  [8, 3, 'Failed', '0–1', '—', '2', '3–5'],
  [8, 3, 'Cancelled', '0–1', '—', '—', '2–5'],
  [5, 5, 'Done', '0–5', '—', '—', '—'],
]

describe('FR-553: SegmentIndicator', () => {
  for (const [n, c, word, done, current, failed, pending] of TABLE) {
    it(`FR553_draws_${String(n)}_${String(c)}_${word.replace(/ /g, '_')}: draws exactly the §4.126 segment states`, () => {
      const { container } = render(<SegmentIndicator n={n} c={c} word={word} />)
      const expected: SegmentState[] = Array<SegmentState>(6)
      for (const i of range(done)) expected[i] = 'done'
      for (const i of range(current)) expected[i] = 'current'
      for (const i of range(failed)) expected[i] = 'failed'
      for (const i of range(pending)) expected[i] = 'pending'
      expect(states(container)).toEqual(expected)
      expect(container.querySelector('svg')).toHaveAttribute('data-kind', 'segments')
    })
  }

  it('FR553_draws_0_0_Running: unknown progress draws the loader', () => {
    const { container } = render(<SegmentIndicator n={0} c={0} word="Running" />)
    expect(container.querySelector('svg')).toHaveAttribute('data-kind', 'indeterminate')
  })

  it('FR553_draws_states: each segment drawn done (ink), current (signal), failed (destructive) or pending (faded)', () => {
    const { container } = render(<SegmentIndicator n={8} c={3} word="Failed" />)
    expect(states(container)).toEqual(['done', 'done', 'failed', 'pending', 'pending', 'pending'])
    const paths = [...container.querySelectorAll('[data-part="segments"] path')]
    expect(paths.map((p) => p.getAttribute('stroke'))).toEqual([
      'currentColor',
      'currentColor',
      'var(--destructive)',
      'currentColor',
      'currentColor',
      'currentColor',
    ])
    expect(paths[3]).toHaveAttribute('opacity', '0.25')
    expect(paths[0]).not.toHaveAttribute('opacity')
  })

  it('FR553_name: the indicator is an image named for the run, e.g. "Run 3 of 8 stages done, waiting for you"', () => {
    render(<SegmentIndicator n={8} c={3} word="Waiting for you" />)
    expect(screen.getByRole('img', { name: 'Run 3 of 8 stages done, waiting for you' })).toBeInTheDocument()
  })

  it('FR553_pulse: the current segment pulses while Running (motion-safe CSS class) and is steady while waiting', () => {
    const running = render(<SegmentIndicator n={8} c={3} word="Running" />)
    const current = running.container.querySelector('[data-state="current"]')
    expect(current).toHaveAttribute('stroke', 'var(--signal)')
    expect(current).toHaveClass('segment-pulse')
    expect(running.container.querySelector('svg')).toHaveAttribute('data-pulse')
    running.unmount()

    const waiting = render(<SegmentIndicator n={8} c={7} word="Waiting for you" />)
    expect(waiting.container.querySelector('[data-state="current"]')).not.toHaveClass('segment-pulse')
    expect(waiting.container.querySelector('svg')).not.toHaveAttribute('data-pulse')
  })

  it('FR553_loader: without a run word (or with n = 0) it is the loader, one signal segment stepping clockwise', () => {
    const { container } = render(
      <div>
        <SegmentLoader />
        <SegmentIndicator n={0} c={0} word="Running" />
      </div>,
    )
    for (const svg of container.querySelectorAll('svg')) {
      expect(svg).toHaveAttribute('data-kind', 'indeterminate')
      const steps = [...svg.querySelectorAll('[data-part="loader"] path')]
      expect(steps).toHaveLength(6)
      // With reduced motion nothing moves: only segment 0 shows the signal.
      expect(steps.map((p) => p.getAttribute('opacity'))).toEqual(['1', '0', '0', '0', '0', '0'])
      // The step delays live in index.css (nth-child, motion-safe block), not in utility classes the shorthand would reset.
      expect(steps.map((p) => p.getAttribute('class'))).toEqual(Array<string>(6).fill('segment-step'))
    }
    expect(screen.getByRole('img', { name: 'Loading' })).toBeInTheDocument()
    expect(screen.getByRole('img', { name: 'Run in progress' })).toBeInTheDocument()
  })

  it('FR552_indicator_small: the indicator draws the small mark under 32 px', () => {
    const { container } = render(
      <div>
        <SegmentIndicator size={16} n={8} c={3} word="Running" />
        <SegmentIndicator size={32} n={8} c={3} word="Running" />
      </div>,
    )
    expect([...container.querySelectorAll('svg')].map((s) => s.getAttribute('data-variant'))).toEqual(['small', 'full'])
  })

  it('FR553_loading_state: the shared LoadingState shows the segment loader (decorative) next to its label', () => {
    render(<LoadingState label="Loading runs…" />)
    const status = screen.getByRole('status')
    expect(status).toHaveTextContent('Loading runs…')
    const loader = status.querySelector('[data-slot="segment-indicator"]')
    expect(loader).toHaveAttribute('aria-hidden', 'true')
    expect(loader).toHaveAttribute('data-kind', 'indeterminate')
    expect(status.querySelector('.animate-spin')).toBeNull()
  })

  for (const theme of THEMES) {
    it(`FR553_axe_${theme}: every state passes axe`, async () => {
      setTheme(theme)
      const { container } = render(
        <div>
          <SegmentIndicator n={8} c={3} word="Running" />
          <SegmentIndicator n={8} c={7} word="Waiting for you" />
          <SegmentIndicator n={8} c={3} word="Failed" />
          <SegmentIndicator n={8} c={3} word="Cancelled" />
          <SegmentIndicator n={5} c={5} word="Done" />
          <SegmentLoader />
        </div>,
      )
      expect(await axeViolations(container)).toEqual([])
    })
  }
})
