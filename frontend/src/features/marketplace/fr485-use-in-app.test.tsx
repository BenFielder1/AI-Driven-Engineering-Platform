import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { messageFor, type ErrorCode } from '../../lib/errors'
import { accessDb, seedGrant } from '../../mocks/handlers/app-access'
import { appEndpoints, appsDb, seedApp } from '../../mocks/handlers/apps'
import { signInAs } from '../../mocks/handlers/auth'
import { marketDb, seedListing } from '../../mocks/handlers/marketplace'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { startRunSnippet } from '../apps/access-model'
import { tokenRequestSnippet } from '../apps/app-rules'

/** A signed-in user with apps (default one, "Acme bot") on the acme-triage listing's page. */
async function openPanel(appNames = ['Acme bot'], listingExtra: Parameters<typeof seedListing>[1] = {}) {
  const listing = seedListing({}, listingExtra)
  signInAs({ systemRole: 'user' })
  const apps = appNames.map((name) => seedApp({ name }))
  const utils = await renderRoute('/marketplace/acme-triage')
  await screen.findByRole('heading', { level: 1, name: 'Acme triage' })
  const panel = await screen.findByRole('region', { name: 'Use in an app' })
  return { ...utils, listing, apps, panel, user: userEvent.setup() }
}

const secretOf = (appId: string) => appsDb.apps.find((a) => a.id === appId)?.secret ?? 'missing'

describe('FR-485, FR-486: the Use in an app panel', () => {
  it('FR485_snippets_after_grant: requesting access shows the token and start-run requests with the client id and scope, never a secret', async () => {
    const { panel, apps, user, container } = await openPanel()
    const app = apps[0]
    if (!app) throw new Error('no app')
    expect(within(panel).getByLabelText('App')).toHaveValue(app.id)
    await user.click(await within(panel).findByRole('button', { name: 'Request access' }))

    const heading = await within(panel).findByRole('heading', { name: 'Acme bot has access' })
    await waitFor(() => {
      expect(heading).toHaveFocus()
    })
    expect(accessDb.grants).toMatchObject([{ appId: app.id, slug: 'acme-triage', state: 'active' }])

    const token = within(panel).getByLabelText('Token request').textContent
    expect(token).toBe(tokenRequestSnippet(appEndpoints.tokenEndpoint, app.clientId, 'pack:acme-triage'))
    expect(token).toContain(`--user "${app.clientId}:$TEVRIN_CLIENT_SECRET"`)
    expect(token).toContain("--data-urlencode 'scope=pack:acme-triage'")

    const start = within(panel).getByLabelText('Start-run request').textContent
    expect(start).toBe(
      startRunSnippet(appEndpoints.consumerApiBaseUrl, 'acme-triage', {
        id: 'acme-triage.triage',
        inputs: [{ key: 'ticket', format: 'json', schema: { type: 'object', required: ['subject'] } }],
      }),
    )
    expect(start).toContain("curl -X POST 'http://localhost:5082/v1/workflows/acme-triage/runs'")
    expect(start).toContain('Authorization: Bearer $TEVRIN_ACCESS_TOKEN')
    expect(JSON.parse(/--data '([\s\S]*)'$/.exec(start)?.[1] ?? 'null') as unknown).toEqual({
      pipeline: 'acme-triage.triage',
      inputs: { ticket: { subject: null } },
    })
    for (const snippet of [token, start]) {
      expect(snippet).not.toContain(secretOf(app.id))
      expect(snippet).not.toContain('tevrin_cs_')
    }
    expect(document.body.innerHTML).not.toContain(secretOf(app.id))
    expect(within(panel).getByText(/Runs are refused until the required ones are set/)).toBeInTheDocument()
    expect(within(panel).getAllByRole('link', { name: 'Acme bot’s access and secrets'.replace('’', "'") })[0]).toHaveAttribute('href', `/apps/${app.id}/access`)
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR485_pick_app: picking another app shows that app’s access and its own client id', async () => {
    const { panel, apps, listing, user } = await openPanel(['Acme bot', 'Beta bot'])
    // The newest app is listed first, so Beta bot is picked by default; Acme bot already has access.
    const acme = apps[0]
    if (!acme) throw new Error('no app')
    expect(within(panel).getByLabelText('App')).toHaveValue(apps[1]?.id)
    seedGrant(acme.id, { packId: listing.listing.packId, slug: 'acme-triage' })
    await user.selectOptions(within(panel).getByLabelText('App'), acme.id)
    expect(await within(panel).findByRole('heading', { name: 'Acme bot has access' })).toBeInTheDocument()
    expect(within(panel).getByLabelText('Token request')).toHaveTextContent(acme.clientId)
    expect(within(panel).queryByRole('button', { name: 'Request access' })).not.toBeInTheDocument()
  })

  it('FR486_repeat: an app that already has access sees its requests at once, with no request button', async () => {
    const listing = seedListing()
    signInAs({ systemRole: 'user' })
    const app = seedApp({ name: 'Acme bot' })
    seedGrant(app.id, { packId: listing.listing.packId, slug: 'acme-triage' })
    await renderRoute('/marketplace/acme-triage')
    const panel = await screen.findByRole('region', { name: 'Use in an app' })
    expect(await within(panel).findByLabelText('Start-run request')).toBeInTheDocument()
    expect(within(panel).queryByRole('button', { name: /Request access/ })).not.toBeInTheDocument()
  })

  it('FR486_blocked_state: a blocked app is told so and can’t request', async () => {
    const listing = seedListing()
    signInAs({ systemRole: 'user' })
    const app = seedApp({ name: 'Acme bot' })
    seedGrant(app.id, { packId: listing.listing.packId, slug: 'acme-triage' }, { state: 'blocked' })
    await renderRoute('/marketplace/acme-triage')
    const panel = await screen.findByRole('region', { name: 'Use in an app' })
    expect(await within(panel).findByText('The publisher has blocked this app. It can’t request this workflow.')).toBeInTheDocument()
    expect(within(panel).queryByRole('button', { name: /Request access/ })).not.toBeInTheDocument()
    expect(within(panel).queryByLabelText('Token request')).not.toBeInTheDocument()
  })

  it('FR486_request_again: a removed grant offers to request access again', async () => {
    const listing = seedListing()
    signInAs({ systemRole: 'user' })
    const app = seedApp({ name: 'Acme bot' })
    seedGrant(app.id, { packId: listing.listing.packId, slug: 'acme-triage' }, { state: 'removed' })
    await renderRoute('/marketplace/acme-triage')
    const panel = await screen.findByRole('region', { name: 'Use in an app' })
    await userEvent.setup().click(await within(panel).findByRole('button', { name: 'Request access again' }))
    expect(await within(panel).findByRole('heading', { name: 'Acme bot has access' })).toBeInTheDocument()
    expect(accessDb.grants[0]?.state).toBe('active')
  })

  const refusals: [ErrorCode, string, (ctx: { appId: string; packId: string }) => void][] = [
    ['NOT_FOUND', 'the listing is no longer visible', () => {
      marketDb.listings = []
    }],
    ['ACCESS_BLOCKED', 'the publisher blocked the app meanwhile', () => {
      server.use(http.post('*/api/apps/:appId/access', () => problem(403, 'ACCESS_BLOCKED', 'Blocked.')))
    }],
    ['PACK_NOT_LISTED', 'the listing was unlisted meanwhile', () => {
      const l = marketDb.listings[0]
      if (l) l.status = 'unlisted'
    }],
    ['LIMIT_EXCEEDED', 'the app has 50 active grants', ({ appId }) => {
      for (let i = 0; i < 50; i++) seedGrant(appId, { packId: `p${String(i)}`, slug: `pack-${String(i)}` })
    }],
  ]

  it.each(refusals)('FR486_request_error_%s: %s shows its copy', async (code, _why, arrange) => {
    const { panel, apps, listing, user } = await openPanel()
    const app = apps[0]
    if (!app) throw new Error('no app')
    const button = await within(panel).findByRole('button', { name: 'Request access' })
    arrange({ appId: app.id, packId: listing.listing.packId })
    await user.click(button)
    const alert = await within(panel).findByRole('alert')
    expect(alert).toHaveTextContent("Access wasn't granted")
    expect(alert).toHaveTextContent(messageFor(code, 'requestAppAccess'))
    expect(within(panel).queryByLabelText('Token request')).not.toBeInTheDocument()
  })
})
