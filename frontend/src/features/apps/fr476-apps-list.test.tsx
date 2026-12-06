import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it, vi } from 'vitest'

import { appsDb, seedApp } from '../../mocks/handlers/apps'
import { signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { APPS_EMPTY_COPY } from './app-rules'

/** Below md (jsdom) the DataTable is a card list named by its caption. */
const list = () => screen.findByRole('list', { name: 'Apps' })

async function openApps() {
  const utils = await renderRoute('/apps')
  await screen.findByRole('heading', { level: 1, name: 'Apps' })
  return { ...utils, user: userEvent.setup() }
}

describe('FR-476: the Apps list', () => {
  it('FR476_list: lists the apps with status, workflow count and last use, linking to each app', async () => {
    signInAs({ systemRole: 'user' })
    const bot = seedApp({ name: 'Acme bot', workflowCount: 2, lastUsedAt: '2026-12-05T09:30:00Z' })
    seedApp({ name: 'Old importer', status: 'disabled' })
    seedApp({ name: 'Someone else', ownerId: 'other-user' })
    const { container } = await openApps()

    const rows = await list()
    expect(within(rows).getByText('Acme bot').closest('a')).toHaveAttribute('href', `/apps/${bot.id}`)
    const row = (name: string) => within(rows).getByText(name).closest('li') as HTMLElement
    expect(within(row('Acme bot')).getByText('Active')).toBeInTheDocument()
    expect(within(row('Acme bot')).getByText('2')).toBeInTheDocument()
    expect(within(row('Old importer')).getByText('Disabled')).toBeInTheDocument()
    expect(within(row('Old importer')).getByText('Never')).toBeInTheDocument()
    expect(within(rows).queryByText('Someone else')).not.toBeInTheDocument()
    expect(screen.getByText('2 apps of 20')).toBeInTheDocument()
    expect(document.title).toBe('Apps · Tevrin')
    // No secret is ever in the list.
    expect(container.textContent).not.toContain('tevrin_cs_')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR476_nav: Apps is in the workspace nav', async () => {
    signInAs({ systemRole: 'user' })
    await openApps()
    const nav = screen.getByRole('navigation', { name: 'Main' })
    expect(within(nav).getByRole('link', { name: 'Apps' })).toHaveAttribute('aria-current', 'page')
  })

  it('FR476_empty: the empty state uses the §7 copy and offers New app', async () => {
    signInAs({ systemRole: 'user' })
    await openApps()
    expect(await screen.findByText('No apps yet')).toBeInTheDocument()
    expect(screen.getByText(`${APPS_EMPTY_COPY}.`)).toBeInTheDocument()
    const links = screen.getAllByRole('link', { name: /New app/ })
    expect(links.length).toBeGreaterThan(0)
    expect(links.every((l) => l.getAttribute('href') === '/apps/new')).toBe(true)
  })

  it('FR476_error: a load error shows the shared error state with a retry', async () => {
    signInAs({ systemRole: 'user' })
    server.use(http.get('*/api/apps', () => problem(500, 'UPSTREAM_ERROR', 'Boom')))
    await openApps()
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Your apps couldn't load")
    expect(within(alert).getByRole('button', { name: 'Try again' })).toBeInTheDocument()
  })

  it('FR476_limit_reached: at 20 apps the New app button gives way to the limit note (FR-472)', async () => {
    signInAs({ systemRole: 'user' })
    for (let i = 0; i < 20; i += 1) {
      seedApp({ name: `App ${String(i)}` })
    }
    await openApps()
    expect(await screen.findByText('You have 20 apps, the most you can have. Delete one to register another.')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /New app/ })).not.toBeInTheDocument()
  })
})

describe('FR-475, FR-476: the initial access token panel', () => {
  it('FR476_iat_shown_once: shows the token once with the ready-to-run registration request', async () => {
    signInAs({ systemRole: 'user' })
    const { user, queryClient } = await openApps()
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })

    await user.click(screen.getByRole('button', { name: 'Create initial access token' }))
    const heading = await screen.findByRole('heading', { name: 'Your initial access token' })
    expect(heading).toHaveFocus()
    expect(screen.getByText("Copy the token or the request now. The token won't be shown again.")).toBeInTheDocument()

    const token = screen.getByLabelText('Initial access token')
    expect(token).toHaveValue(`tevrin_iat_${'1'.padStart(43, 'B')}`)
    const request = screen.getByLabelText('Registration request')
    const snippet = request.textContent
    expect(snippet).toContain("curl -X POST 'http://localhost:5081/connect/register'")
    expect(snippet).toContain(`Authorization: Bearer tevrin_iat_${'1'.padStart(43, 'B')}`)
    expect(snippet).toContain('"grant_types": [\n    "client_credentials"\n  ]')
    expect(snippet).toContain('"client_name": "My app"')
    expect(snippet).toContain('"token_endpoint_auth_method": "client_secret_basic"')

    await user.click(screen.getByRole('button', { name: 'Copy registration request' }))
    expect(writeText).toHaveBeenCalledWith(snippet)
    expect(await screen.findByText('Copied to the clipboard.')).toBeInTheDocument()

    // Never cached: neither the queries nor the mutations hold the token.
    await waitFor(() => {
      expect(JSON.stringify(queryClient.getMutationCache().getAll().map((m) => m.state.data))).not.toContain('tevrin_iat_')
    })
    expect(JSON.stringify(queryClient.getQueryCache().getAll().map((q) => q.state.data))).not.toContain('tevrin_iat_')

    await user.click(screen.getByRole('button', { name: "I've saved it" }))
    expect(screen.queryByLabelText('Initial access token')).not.toBeInTheDocument()
    expect(document.body.textContent).not.toContain('tevrin_iat_')
    // WCAG 2.4.3: focus returns to the create button, not <body>.
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Create initial access token' })).toHaveFocus()
    })
  })

  it('FR476_iat_limit: LIMIT_EXCEEDED names the limit of 5 unexpired tokens', async () => {
    const me = signInAs({ systemRole: 'user' })
    appsDb.initialAccessTokens.set(me.id, 5)
    const { user } = await openApps()
    await user.click(screen.getByRole('button', { name: 'Create initial access token' }))
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("We couldn't create the token")
    expect(alert).toHaveTextContent("You've reached the limit of 5 unexpired initial access tokens.")
  })
})
