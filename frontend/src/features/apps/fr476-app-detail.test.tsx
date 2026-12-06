import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { appEndpoints, appsDb, seedApp } from '../../mocks/handlers/apps'
import { signInAs } from '../../mocks/handlers/auth'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { currentHref, renderRoute } from '../../test/render'
import { tokenRequestSnippet } from './app-rules'
import { appKeys } from './apps-api'

async function openApp(overrides: Parameters<typeof seedApp>[0] = {}) {
  signInAs({ systemRole: 'user' })
  const app = seedApp({ name: 'Acme bot', ...overrides })
  const stored = appsDb.apps.find((a) => a.id === app.id)
  if (!stored) throw new Error('not seeded')
  const utils = await renderRoute(`/apps/${app.id}`)
  await screen.findByRole('heading', { level: 1, name: 'Acme bot' })
  return { ...utils, app, stored, user: userEvent.setup() }
}

const manage = () => within(screen.getByRole('region', { name: 'Manage' }))
const dialog = () => screen.findByRole('alertdialog')

describe('FR-476: the app page', () => {
  it('FR476_detail: shows the client id, token endpoint and consumer API base URL, never the secret', async () => {
    const { app, stored, container } = await openApp()
    const connect = within(screen.getByRole('region', { name: 'Credentials and endpoints' }))
    expect(connect.getByLabelText('Client id')).toHaveValue(app.clientId)
    expect(connect.getByLabelText('Token endpoint')).toHaveValue(appEndpoints.tokenEndpoint)
    expect(connect.getByLabelText('Consumer API base URL')).toHaveValue(appEndpoints.consumerApiBaseUrl)
    expect(connect.getByText(/Hidden\. It was shown once/)).toBeInTheDocument()
    expect(document.body.innerHTML).not.toContain(stored.secret)
    expect(document.title).toBe('Acme bot · Tevrin')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR476_token_request_no_secret: the ready-to-run token request reads the secret from the environment', async () => {
    const { app, stored } = await openApp()
    const snippet = screen.getByLabelText('Token request').textContent
    expect(snippet).toBe(tokenRequestSnippet(appEndpoints.tokenEndpoint, app.clientId))
    expect(snippet).toContain(`curl -X POST '${appEndpoints.tokenEndpoint}'`)
    expect(snippet).toContain(`--user "${app.clientId}:$TEVRIN_CLIENT_SECRET"`)
    expect(snippet).toContain("--data 'grant_type=client_credentials'")
    expect(snippet).not.toContain(stored.secret)
    expect(snippet).not.toContain('tevrin_cs_')
  })

  it('FR473_rotate_once: rotating (confirmed) shows the new secret once; the old one is gone and Done hides it', async () => {
    const { user, stored, queryClient } = await openApp()
    const oldSecret = stored.secret
    await user.click(manage().getByRole('button', { name: 'Rotate secret' }))
    const confirm = await dialog()
    expect(confirm).toHaveTextContent('The current secret stops working at once.')
    await user.click(within(confirm).getByRole('button', { name: 'Rotate secret' }))

    const heading = await screen.findByRole('heading', { name: 'New client secret' })
    await waitFor(() => {
      expect(heading).toHaveFocus()
    })
    expect(stored.secret).not.toBe(oldSecret)
    expect(screen.getByRole('textbox', { name: 'New client secret' })).toHaveValue(stored.secret)
    expect(screen.getByRole('button', { name: 'Copy new client secret' })).toBeInTheDocument()
    expect(screen.getByText("Copy the new secret now. It won't be shown again. The old secret has stopped working.")).toBeInTheDocument()
    await waitFor(() => {
      expect(JSON.stringify(queryClient.getMutationCache().getAll().map((m) => m.state.data))).not.toContain(stored.secret)
    })
    expect(JSON.stringify(queryClient.getQueryCache().getAll().map((q) => q.state.data))).not.toContain(stored.secret)

    await user.click(screen.getByRole('button', { name: "I've saved it" }))
    expect(screen.queryByRole('textbox', { name: 'New client secret' })).not.toBeInTheDocument()
    expect(document.body.innerHTML).not.toContain(stored.secret)
    // WCAG 2.4.3: focus returns to Rotate secret, not <body>.
    await waitFor(() => {
      expect(manage().getByRole('button', { name: 'Rotate secret' })).toHaveFocus()
    })
  })

  it('FR473_rotate_cancel: cancelling the confirmation rotates nothing', async () => {
    const { user, stored } = await openApp()
    const oldSecret = stored.secret
    await user.click(manage().getByRole('button', { name: 'Rotate secret' }))
    await user.click(within(await dialog()).getByRole('button', { name: 'Cancel' }))
    expect(stored.secret).toBe(oldSecret)
    expect(screen.queryByRole('heading', { name: 'New client secret' })).not.toBeInTheDocument()
  })

  it('FR473_disable_enable: disabling (confirmed) shows the disabled banner; enabling clears it', async () => {
    const { user, stored, container } = await openApp()
    await user.click(manage().getByRole('button', { name: 'Disable app' }))
    await user.click(within(await dialog()).getByRole('button', { name: 'Disable app' }))

    const banner = await screen.findByText('This app is disabled.')
    expect(banner.closest('[role="status"]')).toHaveTextContent('Its token requests get invalid_client')
    expect(stored.status).toBe('disabled')
    expect(screen.getByText('Disabled')).toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])

    await user.click(manage().getByRole('button', { name: 'Enable app' }))
    await waitFor(() => {
      expect(screen.queryByText('This app is disabled.')).not.toBeInTheDocument()
    })
    expect(stored.status).toBe('active')
    expect(manage().getByRole('button', { name: 'Disable app' })).toBeInTheDocument()
  })

  it('FR476_disabled_banner: a disabled app opens with the banner', async () => {
    await openApp({ status: 'disabled' })
    expect(screen.getByText('This app is disabled.')).toBeInTheDocument()
    expect(manage().getByRole('button', { name: 'Enable app' })).toBeInTheDocument()
  })

  it('FR472_delete: deleting (confirmed) removes the app and returns to the list without refetching it', async () => {
    const { user, app, queryClient } = await openApp()
    await user.click(manage().getByRole('button', { name: 'Delete app' }))
    const confirm = await dialog()
    expect(confirm).toHaveTextContent('This can’t be undone.')

    const detailGets: string[] = []
    const record = ({ request }: { request: Request }) => {
      if (request.method === 'GET' && new URL(request.url).pathname === `/api/apps/${app.id}`) {
        detailGets.push(request.url)
      }
    }
    server.events.on('request:start', record)
    try {
      await user.click(within(confirm).getByRole('button', { name: 'Delete app' }))
      await waitFor(() => {
        expect(currentHref()).toBe('/apps')
      })
      expect(await screen.findByText('No apps yet')).toBeInTheDocument()
      expect(screen.queryByText('App not found')).not.toBeInTheDocument()
      await waitFor(() => {
        expect(queryClient.getQueryCache().find({ queryKey: appKeys.detail(app.id) })).toBeUndefined()
      })
      expect(detailGets).toEqual([])
    } finally {
      server.events.removeListener('request:start', record)
    }
    expect(appsDb.apps).toHaveLength(0)
  })

  it('FR472_edit_stale: a save over a newer version shows the CONFLICT copy', async () => {
    const { user, stored } = await openApp()
    stored.version += 1
    const details = within(screen.getByRole('form', { name: 'Details' }))
    await user.type(details.getByLabelText('Description (optional)'), 'New text')
    await user.click(details.getByRole('button', { name: 'Save details' }))
    const summary = await details.findByText('Someone else changed this at the same time. Reload and try again.')
    expect(summary.closest('[role="alert"]')).toHaveTextContent("We couldn't save the app")
    expect(stored.description).toBeNull()
  })

  it('FR472_edit: saves the details, clearing the description with ""', async () => {
    const { user, stored } = await openApp({ description: 'Old text' })
    const details = within(screen.getByRole('form', { name: 'Details' }))
    await user.clear(details.getByLabelText('Name'))
    await user.type(details.getByLabelText('Name'), 'Acme helper')
    await user.clear(details.getByLabelText('Description (optional)'))
    await user.click(details.getByRole('button', { name: 'Save details' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Acme helper' })).toBeInTheDocument()
    expect(stored.name).toBe('Acme helper')
    expect(stored.description).toBeNull()
  })

  it('FR472_edit_conflict: a name another of the user\'s apps has shows on the name field', async () => {
    const { user } = await openApp()
    seedApp({ name: 'Second bot' })
    const details = within(screen.getByRole('form', { name: 'Details' }))
    await user.clear(details.getByLabelText('Name'))
    await user.type(details.getByLabelText('Name'), 'Second bot')
    await user.click(details.getByRole('button', { name: 'Save details' }))
    expect(await details.findAllByText('You already have an app with this name.')).not.toHaveLength(0)
  })

  it('FR476_not_found: another user\'s app (or a missing one) shows App not found', async () => {
    signInAs({ systemRole: 'user' })
    const other = seedApp({ ownerId: 'someone-else' })
    await renderRoute(`/apps/${other.id}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'App not found' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to apps' })).toHaveAttribute('href', '/apps')
  })
})
