import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { seedFixtureRun, seedSdlcRun } from '../../mocks/handlers/pipeline-seeds'
import { addPipelineGate } from '../../mocks/handlers/pipeline-store'
import { seedEngineProject, seedProject } from '../../mocks/handlers/projects'
import { renderRoute } from '../../test/render'

/** The inbox row whose h2 is `title` (cheap DOM queries: the rows hold many roles). */
function row(title: string): Promise<HTMLElement> {
  return waitFor(() => {
    const found = screen.getAllByTestId('gate-inbox-row').find((li) => li.querySelector('h2')?.textContent === title)
    if (!found) {
      throw new Error(`No row titled ${title}`)
    }
    return found
  })
}

/** A row's link whose text starts with `text`, once it shows (links wait for the project kinds). */
async function linkIn(title: string, text: string): Promise<HTMLAnchorElement> {
  const li = await row(title)
  return waitFor(() => {
    const found = [...li.querySelectorAll('a')].find((a) => a.textContent.startsWith(text))
    if (!found) {
      throw new Error(`No link ${text} in ${title}`)
    }
    return found
  })
}

/** Waits until each titled row has `count` links, then returns them as "text -> href". */
async function linksOf(expected: Record<string, number>): Promise<Record<string, string[]>> {
  let result: Record<string, string[]> = {}
  await waitFor(
    () => {
      result = Object.fromEntries(
        screen
          .getAllByTestId('gate-inbox-row')
          .map((li) => [li.querySelector('h2')?.textContent ?? '', [...li.querySelectorAll('a')].map((a) => `${a.textContent} -> ${a.getAttribute('href') ?? ''}`)]),
      )
      for (const [title, count] of Object.entries(expected)) {
        expect(result[title]).toHaveLength(count)
      }
    },
    { timeout: 10_000 },
  )
  return result
}

/** An SDLC project waiting on its spec approval, and an engine project whose run waits on a report approval. */
function seedKinds() {
  signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const sdlcProject = seedProject({ name: 'Inventory tracker' })
  const engineProject = seedEngineProject({ name: 'Morning runs', packId: 'coach' })
  const sdlc = seedSdlcRun(sdlcProject)
  const engine = seedFixtureRun(engineProject)
  return { sdlcProject, engineProject, sdlc, engine }
}

// The first render of /gates loads its route files and every row's definition cold, so it gets more than the default.
describe('FR-448: the gate inbox for every kind', { timeout: 40_000 }, () => {
  it('FR448_lists_both_kinds: each row names its project and links to its run page; SDLC artifacts keep their page', async () => {
    const { sdlcProject, engineProject, engine } = seedKinds()
    await renderRoute('/gates')
    // One wait: both rows with their links (the links show once the project kinds have loaded).
    const links = await linksOf({ 'Spec approval': 2, 'Report approval': 1 })

    const spec = links['Spec approval'] ?? []
    // An SDLC project's run is its Overview (it has no Pipeline tab since FR-447); its artifact keeps its page.
    // FR-567: the gate card leads with what it decides on, so the artifact link comes first.
    expect(spec).toEqual([
      `Technical specification v2 -> /build/${sdlcProject.id}/artifacts/technical_specification?version=2`,
      `Open run in Inventory tracker -> /build/${sdlcProject.id}`,
    ])
    expect(within(await row('Spec approval')).getByText('Inventory tracker')).toBeInTheDocument()

    // The engine project's gate links to its run page, never to an SDLC page; its artifact has no page.
    expect(links['Report approval']).toEqual([`Open run in Morning runs -> /engine/${engineProject.id}/runs/${engine.run.id}`])
    const report = await row('Report approval')
    expect(within(report).getByText('Morning runs')).toBeInTheDocument()
    expect(within(report).getByText('Check report v2').closest('a')).toBeNull()
  })

  it('FR448_engine_escalation: a gate the inbox can\'t decide links to the engine project', async () => {
    const { engineProject, engine } = seedKinds()
    addPipelineGate(engine, { type: 'escalation', title: 'Escalation' })
    await renderRoute('/gates')
    expect(await linkIn('Escalation', 'Open project')).toHaveAttribute('href', `/engine/${engineProject.id}`)
  })
})
