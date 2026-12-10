import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { accessDb, seedGrant, seedPackSecrets, seedSecretValue } from '../../mocks/handlers/app-access'
import { seedApp } from '../../mocks/handlers/apps'
import { signInAs } from '../../mocks/handlers/auth'
import { seedListing } from '../../mocks/handlers/marketplace'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { ACCESS_EMPTY_COPY } from './access-model'

/** A signed-in user with app "Acme bot"; `arrange` seeds its grants before the Access page renders. */
async function openAccess(arrange: (appId: string) => void = () => undefined) {
  signInAs({ systemRole: 'user' })
  const app = seedApp({ name: 'Acme bot' })
  arrange(app.id)
  const utils = await renderRoute(`/apps/${app.id}/access`)
  await screen.findByRole('heading', { level: 1, name: 'Access' })
  return { ...utils, app, user: userEvent.setup() }
}

const workflow = (title: string) => screen.findByRole('region', { name: title })

describe('FR-486, FR-487: the app’s Access page', () => {
  it('FR486_access_list: lists each workflow with its state, scope and actions; a blocked one has no action', async () => {
    const { container } = await openAccess((appId) => {
      seedGrant(appId, { packId: 'p1', slug: 'acme-triage', title: 'Acme triage' }, { changedAt: '2026-12-05T10:00:00Z' })
      seedGrant(appId, { packId: 'p2', slug: 'coach', title: 'Coach', official: true }, { state: 'removed', changedAt: '2026-12-04T10:00:00Z' })
      seedGrant(appId, { packId: 'p3', slug: 'billing-bot', title: 'Billing bot' }, { state: 'blocked', changedAt: '2026-12-03T10:00:00Z' })
    })
    const triage = within(await workflow('Acme triage'))
    expect(triage.getByText('Active')).toBeInTheDocument()
    expect(triage.getByText('pack:acme-triage')).toBeInTheDocument()
    expect(triage.getByRole('button', { name: 'Remove access to Acme triage' })).toBeInTheDocument()
    expect(triage.getByRole('link', { name: 'View in the marketplace: Acme triage' })).toHaveAttribute('href', '/marketplace/acme-triage')
    const coach = within(await workflow('Coach'))
    expect(coach.getByText('Removed')).toBeInTheDocument()
    expect(coach.getByRole('button', { name: 'Request access to Coach again' })).toBeInTheDocument()
    const billing = within(await workflow('Billing bot'))
    expect(billing.getByText('The publisher has blocked this app. It can’t request this workflow.')).toBeInTheDocument()
    expect(billing.queryByRole('button')).not.toBeInTheDocument()
    expect(screen.getByText(/1 of 50 workflows in use/)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Acme bot' })).toHaveAttribute('href', expect.stringMatching(/^\/apps\/[^/]+$/))
    expect(document.title).toBe('Access · Acme bot · Tevrin')
    await waitFor(() => {
      expect(screen.getAllByText(/It needs no values from you/)).toHaveLength(3)
    })
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR486_access_empty: with no grants, the empty state links to the marketplace', async () => {
    await openAccess()
    expect(await screen.findByRole('heading', { name: ACCESS_EMPTY_COPY })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Browse the marketplace' })).toHaveAttribute('href', '/marketplace')
  })

  it('FR487_remove: Remove is confirmed, the grant becomes Removed, focus stays on its button and the values are kept', async () => {
    const { app, user } = await openAccess((appId) => {
      seedGrant(appId, { packId: 'p1', slug: 'acme-triage', title: 'Acme triage' })
      seedPackSecrets('acme-triage', [{ name: 'CRM_TOKEN', description: null, providedBy: 'consumer', hosts: ['api.acme.test'] }])
      seedSecretValue(appId, 'acme-triage', 'CRM_TOKEN', 'crm-value-9876', ['api.acme.test'])
    })
    const triage = within(await workflow('Acme triage'))
    await user.click(triage.getByRole('button', { name: 'Remove access to Acme triage' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Remove access to Acme triage?' })
    expect(dialog).toHaveTextContent('Its secret values are kept')
    await user.click(within(dialog).getByRole('button', { name: 'Remove access' }))
    expect(await triage.findByText('Removed')).toBeInTheDocument()
    const again = triage.getByRole('button', { name: 'Request access to Acme triage again' })
    await waitFor(() => {
      expect(again).toHaveFocus()
    })
    expect(accessDb.grants[0]?.state).toBe('removed')
    expect(accessDb.values.has(`${app.id}|acme-triage|CRM_TOKEN`)).toBe(true)
  })

  it('FR487_request_again: a removed grant becomes active again', async () => {
    const { user } = await openAccess((appId) => {
      const listing = seedListing()
      seedGrant(appId, { packId: listing.listing.packId, slug: 'acme-triage', title: 'Acme triage' }, { state: 'removed' })
    })
    const triage = within(await workflow('Acme triage'))
    await user.click(triage.getByRole('button', { name: 'Request access to Acme triage again' }))
    expect(await triage.findByText('Active')).toBeInTheDocument()
    await waitFor(() => {
      expect(triage.getByRole('button', { name: 'Remove access to Acme triage' })).toHaveFocus()
    })
  })

  it('FR523_secrets_needed_banner: an active workflow with a required secret not set shows the banner', async () => {
    await openAccess((appId) => {
      seedGrant(appId, { packId: 'p1', slug: 'acme-triage', title: 'Acme triage' })
      seedPackSecrets('acme-triage', [
        { name: 'CRM_TOKEN', description: 'Your CRM token', providedBy: 'consumer', hosts: ['api.acme.test'] },
        { name: 'GEO_KEY', description: null, providedBy: 'either', hosts: ['geo.example'] },
      ])
    })
    expect(await screen.findByText('Secrets needed')).toBeInTheDocument()
    expect(screen.getByText('Acme triage: CRM_TOKEN')).toBeInTheDocument()
  })
})
