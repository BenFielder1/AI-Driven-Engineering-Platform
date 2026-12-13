import { act, fireEvent, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { renderRoute, renderWithProviders } from '../../../test/render'
import { initialReplay, replayReducer, stageViews, type ReplayState } from '../components/demo/demo-replay'
import { demoGate, demoSteps, GATE_STEP_INDEX } from '../content/demo-run'
import { DOCS_URL } from '../../../lib/site'
import { DemoPage, STEP_MS } from './demo-page'

let fetchSpy: ReturnType<typeof vi.spyOn>

beforeEach(() => {
  fetchSpy = vi.spyOn(globalThis, 'fetch')
})

afterEach(() => {
  vi.useRealTimers()
  setTheme('light')
})

function renderDemo() {
  return renderWithProviders(<DemoPage />)
}

const indicator = () => screen.getByTestId('demo-run-header').querySelector('[data-slot="segment-indicator"]')
const button = (name: string | RegExp) => screen.getByRole('button', { name })

/** Let Play's timer fire `steps` times, one step at a time (each step schedules the next after it renders). */
function tick(steps: number) {
  for (let i = 0; i < steps; i++) {
    act(() => {
      vi.advanceTimersByTime(STEP_MS)
    })
  }
}

/** Press Next step until the replay stops at the gate. */
function nextToGate() {
  for (let i = 0; i < GATE_STEP_INDEX; i++) {
    fireEvent.click(button('Next step'))
  }
}

describe('FR-561 sample run', () => {
  it('FR561_labelled: the sample notice is at the top, with one h1, the run header and its indicator', () => {
    renderDemo()

    expect(screen.getByTestId('demo-notice')).toHaveTextContent('A sample run with example data. No account needed.')
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
    expect(screen.getByRole('heading', { level: 1 })).toHaveAccessibleName(/^Sample run/)
    expect(indicator()).toHaveAccessibleName('Run 0 of 8 stages done, running')
    expect(screen.getByTestId('demo-run-header')).toHaveTextContent('Scout the posting')
    expect(screen.getByRole('button', { name: 'Play' })).toBeEnabled()
    expect(screen.queryByTestId('demo-gate-card')).not.toBeInTheDocument()
  })

  it('FR561_play_stops_at_gate: Play steps through the stages and stops at Review and send it yourself, waiting for you', () => {
    vi.useFakeTimers()
    renderDemo()

    fireEvent.click(button('Play'))
    expect(button('Pause')).toBeInTheDocument()
    tick(GATE_STEP_INDEX + 3)

    expect(indicator()).toHaveAccessibleName('Run 6 of 8 stages done, waiting for you')
    expect(screen.getByTestId('demo-graph').querySelector('[aria-current="step"]')).toHaveAttribute('data-stage', 'review')
    const card = within(screen.getByTestId('demo-gate-card'))
    expect(card.getByRole('heading', { name: 'Review and send it yourself' })).toBeInTheDocument()
    expect(card.getByText(demoGate.approveDoes)).toBeInTheDocument()
    expect(card.getByText(demoGate.rejectDoes)).toBeInTheDocument()
    expect(button('Play')).toBeDisabled()
    expect(button('Next step')).toBeDisabled()
  })

  it('FR561_reject_then_approve: Reject shows what the definition does and offers Approve; Approve finishes the run and shows the closing CTA', () => {
    vi.useFakeTimers()
    renderDemo()
    nextToGate()

    fireEvent.click(button('Reject'))
    const rejected = within(screen.getByTestId('demo-rejected'))
    expect(rejected.getByText(demoGate.rejected.body)).toBeInTheDocument()
    expect(indicator()).toHaveAccessibleName('Run 6 of 8 stages done, waiting for you')

    fireEvent.click(rejected.getByRole('button', { name: 'Approve instead' }))
    tick(2)

    expect(indicator()).toHaveAccessibleName('Run done, 8 of 8 stages done')
    expect(screen.getByTestId('demo-gate-card')).toHaveTextContent('Approved by you')
    const end = within(screen.getByTestId('demo-end'))
    expect(end.getByRole('heading', { level: 2, name: 'That’s a Tevrin run. Build your own.' })).toBeInTheDocument()
    expect(end.getByRole('link', { name: 'Get started' })).toHaveAttribute('href', '/register')
    expect(end.getByRole('link', { name: /^Read the docs/ })).toHaveAttribute('href', DOCS_URL)
    expect(screen.getByRole('button', { name: 'Play again' })).toBeInTheDocument()
  })

  it('FR561_no_api: the replay makes no request at all, from Play to the end', () => {
    vi.useFakeTimers()
    renderDemo()
    fireEvent.click(button('Play'))
    tick(GATE_STEP_INDEX + 1)
    fireEvent.click(button('Approve'))
    tick(3)

    expect(screen.getByTestId('demo-end')).toBeInTheDocument()
    expect(fetchSpy).not.toHaveBeenCalled()
  })

  it('FR561_artefacts: JSON artefacts open as JSON, and the application pack as rendered Markdown', async () => {
    renderDemo()
    fireEvent.click(button('Next step'))
    const viewer = within(screen.getByTestId('demo-artefact-viewer'))
    expect(viewer.getByRole('group', { name: 'Job v1 (JSON)' })).toHaveTextContent('"company": "Fernhill Foods"')

    for (let i = 1; i < GATE_STEP_INDEX; i++) {
      fireEvent.click(button('Next step'))
    }
    fireEvent.click(button('Open the application pack'))

    const pack = await viewer.findByRole('article', { name: 'Application pack v1' })
    expect(within(pack).getByRole('heading', { name: 'Application: Data Analyst, Fernhill Foods' })).toBeInTheDocument()
    expect(within(pack).getByRole('heading', { name: 'Cover letter' })).toBeInTheDocument()
    expect(button(/^Application pack/)).toHaveAttribute('aria-pressed', 'true')
  })

  it('FR561_why_panel: the gate card’s Why panel is collapsed and opens with its button', () => {
    renderDemo()
    nextToGate()
    const why = button('Why')

    expect(why).toHaveAttribute('aria-expanded', 'false')
    fireEvent.click(why)
    expect(why).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByRole('region', { name: 'Why' })).toHaveTextContent('CV traceability: passed')
  })

  it.each(THEMES.map((t) => [t]))('FR561_axe: /demo at the gate has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    await renderRoute('/demo')
    await screen.findByRole('heading', { level: 1 })
    nextToGate()

    expect(await axeViolations(document.body)).toEqual([])
  })
})

describe('FR-561 replay rules', () => {
  const run = (...actions: Parameters<typeof replayReducer>[1][]) => actions.reduce<ReplayState>(replayReducer, initialReplay)

  it('FR561_reducer_gate: Next stops at the gate, Play does nothing there, Reject keeps it waiting, Approve moves on and plays', () => {
    const atGate = run(...Array.from({ length: GATE_STEP_INDEX + 2 }, () => ({ type: 'next' }) as const))
    expect(atGate.step).toBe(GATE_STEP_INDEX)
    expect(run(...Array.from({ length: GATE_STEP_INDEX }, () => ({ type: 'next' }) as const), { type: 'play' }).playing).toBe(false)
    const rejected = replayReducer(atGate, { type: 'reject' })
    expect(rejected).toMatchObject({ step: GATE_STEP_INDEX, decision: 'rejected' })
    expect(replayReducer(rejected, { type: 'approve' })).toEqual({ step: GATE_STEP_INDEX + 1, decision: 'approved', playing: true })
  })

  it('FR561_reducer_end: the last step stops playing and Play again restarts', () => {
    const end = run(...Array.from({ length: GATE_STEP_INDEX }, () => ({ type: 'next' }) as const), { type: 'approve' }, { type: 'next' })
    expect(end).toEqual({ step: demoSteps.length - 1, decision: 'approved', playing: false })
    expect(replayReducer(end, { type: 'restart' })).toEqual(initialReplay)
  })

  it('FR561_stage_views: §4.126 inputs per step: done stages, the current one running or waiting, the rest pending', () => {
    expect(stageViews(0)).toEqual(['running', 'pending', 'pending', 'pending', 'pending', 'pending', 'pending', 'pending'])
    expect(stageViews(GATE_STEP_INDEX)).toEqual(['done', 'done', 'done', 'done', 'done', 'done', 'waiting', 'pending'])
    expect(stageViews(demoSteps.length - 1)).toEqual(['done', 'done', 'done', 'done', 'done', 'done', 'approved', 'done'])
  })
})
