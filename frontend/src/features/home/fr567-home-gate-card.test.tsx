import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { seedFixtureRun } from '../../mocks/handlers/pipeline-seeds'
import { seedEngineProject } from '../../mocks/handlers/projects'
import { server } from '../../mocks/server'
import { renderRoute } from '../../test/render'

describe('FR-567: Home\'s compact gate card', () => {
  it('FR567_home_compact_card: a waiting row says what is decided and what Approve does, with no new fetch per row beyond the graph', async () => {
    const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedEngineProject({ name: 'Morning runs', packId: 'coach', members: [{ userId: me.id, role: 'owner' }] })
    seedFixtureRun(project)
    const graphs: string[] = []
    server.events.on('request:start', ({ request }) => {
      if (new URL(request.url).pathname.endsWith('/graph')) {
        graphs.push(request.url)
      }
    })
    try {
      await renderRoute('/home')
      const waiting = await screen.findByRole('region', { name: 'Waiting for you' })
      const row = await within(waiting).findByTestId('waiting-item')
      expect(row).toHaveAttribute('data-slot', 'gate-card')
      await waitFor(() => {
        expect(within(row).getByTestId('gate-decides')).toHaveTextContent('Decides on Check report v2')
      })
      const choices = await within(row).findByTestId('gate-consequences')
      // Compact: Approve's consequence only, from the definition graph.
      expect(within(choices).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Approve starts “Summarise”.'])
      // The row stays a summary: no decide buttons, no Why panel, no description.
      expect(within(row).queryByRole('button', { name: /Approve|Reject/ })).not.toBeInTheDocument()
      // D-1.0.0-102: it links to the full card on the run page.
      const full = within(row).getByRole('link', { name: /^Open the full gate card for / })
      expect(full.getAttribute('href')).toMatch(new RegExp(`^/engine/${project.id}/runs/[^#]+#gate-card-`))
      // One graph request for the pinned definition, cached for good.
      expect(new Set(graphs).size).toBe(1)
    } finally {
      server.events.removeAllListeners()
    }
  })
})
