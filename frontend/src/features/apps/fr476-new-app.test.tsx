import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it, vi } from 'vitest'

import { appsDb, seedApp } from '../../mocks/handlers/apps'
import { signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { currentHref, renderRoute } from '../../test/render'

async function openNew() {
  signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
  const utils = await renderRoute('/apps/new')
  await screen.findByRole('heading', { level: 1, name: 'New app' })
  return { ...utils, user: userEvent.setup() }
}

/** Everything TanStack Query holds, as text: secrets must never be in it. */
function cachedText(queryClient: Awaited<ReturnType<typeof renderRoute>>['queryClient']): string {
  return JSON.stringify([
    queryClient.getQueryCache().getAll().map((q) => q.state.data),
    queryClient.getMutationCache().getAll().map((m) => [m.state.data, m.state.variables]),
  ])
}

/** Everything in local and session storage, as text. */
function storedText(): string {
  const all: string[] = []
  for (const storage of [window.localStorage, window.sessionStorage]) {
    for (let i = 0; i < storage.length; i += 1) {
      const key = storage.key(i) ?? ''
      all.push(key, storage.getItem(key) ?? '')
    }
  }
  return all.join(' ')
}

describe('FR-476: register an app', () => {
  it('FR476_create_secret_once: shows the client id and secret once with copy buttons, and the app never shows the secret', async () => {
    const { user, queryClient, container } = await openNew()
    expect(document.title).toBe('New app · Tevrin')
    expect(await axeViolations(container)).toEqual([])

    await user.type(screen.getByLabelText('Name'), 'Acme bot')
    await user.type(screen.getByLabelText('Description (optional)'), 'Starts runs from our CRM.')
    await user.click(screen.getByRole('button', { name: 'Register app' }))

    const heading = await screen.findByRole('heading', { name: 'Acme bot is registered' })
    expect(heading).toHaveFocus()
    expect(screen.getByText("Copy the client secret now. It won't be shown again: if you lose it, rotate it to get a new one.")).toBeInTheDocument()
    const stored = appsDb.apps[0]
    if (!stored) throw new Error('no app was created')
    expect(screen.getByLabelText('Client id')).toHaveValue(stored.clientId)
    expect(screen.getByLabelText('Client secret')).toHaveValue(stored.secret)
    expect(stored.description).toBe('Starts runs from our CRM.')

    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    await user.click(screen.getByRole('button', { name: 'Copy client secret' }))
    expect(writeText).toHaveBeenCalledWith(stored.secret)
    expect(await screen.findByText('Copied to the clipboard.')).toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])

    // The secret is only in the page's state: not in the query cache, the mutation cache or the URL.
    await waitFor(() => {
      expect(cachedText(queryClient)).not.toContain(stored.secret)
    })
    expect(currentHref()).toBe('/apps/new')
    expect(storedText()).not.toContain(stored.secret)

    await user.click(screen.getByRole('button', { name: "I've saved it, open the app" }))
    await waitFor(() => {
      expect(currentHref()).toBe(`/apps/${stored.id}`)
    })
    expect(await screen.findByRole('heading', { level: 1, name: 'Acme bot' })).toBeInTheDocument()
    expect(screen.getAllByLabelText('Client id')[0]).toHaveValue(stored.clientId)
    expect(document.body.textContent).not.toContain(stored.secret)
    expect(container.innerHTML).not.toContain(stored.secret)

    // A reload of /apps/{id} shows the client id but never the secret.
    cleanup()
    await renderRoute(`/apps/${stored.id}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Acme bot' })).toBeInTheDocument()
    expect(screen.getAllByLabelText('Client id')[0]).toHaveValue(stored.clientId)
    expect(document.body.innerHTML).not.toContain(stored.secret)
  })

  it('FR476_leave_drops_secret: leaving while the secret shows and coming back to /apps/new shows the form, no secret', async () => {
    const { user } = await openNew()
    await user.type(screen.getByLabelText('Name'), 'Acme bot')
    await user.click(screen.getByRole('button', { name: 'Register app' }))
    await screen.findByRole('heading', { name: 'Acme bot is registered' })
    const stored = appsDb.apps[0]
    if (!stored) throw new Error('no app was created')

    await user.click(within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: 'Apps' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Apps' })).toBeInTheDocument()
    expect(document.body.innerHTML).not.toContain(stored.secret)

    const [newApp] = screen.getAllByRole('link', { name: /New app/ })
    if (!newApp) throw new Error('no New app link')
    await user.click(newApp)
    expect(await screen.findByRole('heading', { level: 1, name: 'New app' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Register app' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: /is registered/ })).not.toBeInTheDocument()
    expect(document.body.innerHTML).not.toContain(stored.secret)
  })

  it('FR476_validation: a missing name and a website that is not an absolute URL are refused before posting', async () => {
    const { user } = await openNew()
    await user.type(screen.getByLabelText('Website (optional)'), 'example.com')
    await user.click(screen.getByRole('button', { name: 'Register app' }))
    expect(await screen.findAllByText('Enter a name for the app.')).not.toHaveLength(0)
    expect(screen.getAllByText('Enter an absolute http or https URL, such as https://example.com.')).not.toHaveLength(0)
    expect(appsDb.apps).toHaveLength(0)
  })

  it('FR476_conflict: a name the user already has shows the CONFLICT copy on the name', async () => {
    const { user } = await openNew()
    seedApp({ name: 'Acme bot' })
    await user.type(screen.getByLabelText('Name'), 'acme bot')
    await user.click(screen.getByRole('button', { name: 'Register app' }))
    expect(await screen.findAllByText('You already have an app with this name.')).not.toHaveLength(0)
    expect(screen.getByLabelText('Name')).toHaveAttribute('aria-invalid', 'true')
    expect(screen.queryByRole('heading', { name: /is registered/ })).not.toBeInTheDocument()
  })

  it('FR476_conflict: a CONFLICT without a field error still names the duplicate name (lib/errors createApp)', async () => {
    const { user } = await openNew()
    server.use(http.post('*/api/apps', () => problem(409, 'CONFLICT', 'Taken.')))
    await user.type(screen.getByLabelText('Name'), 'Acme bot')
    await user.click(screen.getByRole('button', { name: 'Register app' }))
    expect(await screen.findAllByText('You already have an app with this name. Choose another name.')).not.toHaveLength(0)
  })

  it('FR476_limit: LIMIT_EXCEEDED names the limit of 20 apps', async () => {
    const { user } = await openNew()
    for (let i = 0; i < 20; i += 1) {
      seedApp({ name: `App ${String(i)}` })
    }
    await user.type(screen.getByLabelText('Name'), 'One more')
    await user.click(screen.getByRole('button', { name: 'Register app' }))
    const alert = await screen.findByText("You've reached the limit of 20 apps.")
    expect(alert.closest('[role="alert"]')).toHaveTextContent("We couldn't register the app")
    expect(appsDb.apps).toHaveLength(20)
  })
})
