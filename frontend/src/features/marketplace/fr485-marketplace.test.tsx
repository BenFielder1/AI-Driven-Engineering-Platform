import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { seedApp } from '../../mocks/handlers/apps'
import { authDb, signInAs } from '../../mocks/handlers/auth'
import { marketDb, seedListing, seedPrivateListing } from '../../mocks/handlers/marketplace'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { parseMarketplaceSearch } from './marketplace-model'

async function openMarketplace(path = '/marketplace') {
  signInAs({ systemRole: 'user' })
  const utils = await renderRoute(path)
  await screen.findByRole('heading', { level: 1, name: 'Marketplace' })
  return { ...utils, user: userEvent.setup() }
}

const results = () => screen.findByRole('list', { name: 'Workflows' })
const summary = () => screen.getByText(/^Showing/)

describe('FR-485: /marketplace', () => {
  it('FR485_browse: lists the visible listings with publisher, version, badges and tags; titles link to their pages', async () => {
    seedListing()
    seedListing({ slug: 'coach', title: 'Coach', official: true, publisher: 'Tevrin', tags: ['fitness'], latestVersion: '1.0.0' })
    seedListing({ slug: 'acme-private', title: 'Acme private', visibility: 'private', seenAs: 'invited', tags: [] })
    const { container } = await openMarketplace()
    const list = await results()
    expect(within(list).getAllByRole('listitem').filter((li) => li.parentElement === list)).toHaveLength(3)
    expect(within(list).getByRole('link', { name: 'Acme triage' })).toHaveAttribute('href', '/marketplace/acme-triage')
    expect(within(list).getByText('Official')).toBeInTheDocument()
    expect(within(list).getByText('Private · Invited')).toBeInTheDocument()
    expect(within(list).getByText('By Tevrin · Version 1.0.0')).toBeInTheDocument()
    expect(summary()).toHaveTextContent('Showing 1–3 of 3 workflows')
    expect(document.title).toBe('Marketplace · Tevrin')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR485_tag_search: searching for a tag sends it and shows only the tagged results returned', async () => {
    seedListing({ slug: 'acme-triage', title: 'Acme triage', tags: ['support', 'crm'] })
    seedListing({ slug: 'billing-bot', title: 'Billing bot', tags: ['finance'] })
    seedListing({ slug: 'crm-sync', title: 'CRM sync', tags: ['crm'] })
    const { user } = await openMarketplace()
    await results()
    await user.type(screen.getByLabelText('Tag'), 'crm')
    await waitFor(() => {
      expect(within(screen.getByRole('list', { name: 'Workflows' })).queryByText('Billing bot')).not.toBeInTheDocument()
    })
    const list = await results()
    expect(within(list).getByRole('link', { name: 'Acme triage' })).toBeInTheDocument()
    expect(within(list).getByRole('link', { name: 'CRM sync' })).toBeInTheDocument()
    expect(marketDb.requests.at(-1)?.searchParams.get('tag')).toBe('crm')
    expect(summary()).toHaveTextContent('Showing 1–2 of 2 workflows tagged crm')
  })

  it('FR485_tag_link: a tag on a result filters by it; an invalid tag is an error and isn’t sent', async () => {
    seedListing({ slug: 'acme-triage', tags: ['support'] })
    seedListing({ slug: 'other', title: 'Other', tags: ['finance'] })
    const { user, router } = await openMarketplace()
    await user.click(within(await results()).getByRole('link', { name: 'Show workflows tagged support' }))
    await waitFor(() => {
      expect(router.state.location.search).toEqual({ tag: 'support' })
    })
    await waitFor(() => {
      expect(screen.queryByText('Other')).not.toBeInTheDocument()
    })
    const tag = screen.getByLabelText('Tag')
    await user.clear(tag)
    await user.type(tag, 'Not a tag!')
    expect(await screen.findByText('A tag is up to 30 lower-case letters, digits and hyphens.')).toBeInTheDocument()
    expect(marketDb.requests.some((u) => u.searchParams.get('tag') === 'not a tag!')).toBe(false)
  })

  it('FR485_filter: the filter goes to the API as `filter`, and paging moves through the results', async () => {
    for (let i = 1; i <= 21; i++) {
      seedListing({ slug: `pack-${String(i)}`, title: `Pack ${String(i)}`, official: i === 3 })
    }
    const { user } = await openMarketplace()
    await results()
    expect(summary()).toHaveTextContent('Showing 1–20 of 21 workflows')
    await user.click(screen.getByRole('button', { name: 'Next page' }))
    await waitFor(() => {
      expect(summary()).toHaveTextContent('Showing 21–21 of 21 workflows')
    })
    await user.selectOptions(screen.getByLabelText('Show'), 'Official')
    await waitFor(() => {
      expect(marketDb.requests.at(-1)?.searchParams.get('filter')).toBe('official')
    })
    expect(marketDb.requests.at(-1)?.searchParams.get('page')).toBe('1')
    expect(within(await results()).getByRole('link', { name: 'Pack 3' })).toBeInTheDocument()
  })

  it('FR485_empty: nothing matches shows “No workflows match” and Clear filters', async () => {
    seedListing()
    const { user } = await openMarketplace('/marketplace?search=nothing')
    expect(await screen.findByRole('heading', { name: 'No workflows match' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Clear filters' }))
    expect(await results()).toBeInTheDocument()
  })

  it('FR485_private_hidden: an uninvited user doesn’t see a private listing in browse, and its page is not found (§4.108)', async () => {
    seedListing({ slug: 'acme-triage', title: 'Acme triage' })
    seedPrivateListing(['ana@acme.test'], { slug: 'acme-private', title: 'Acme private' })
    signInAs({ systemRole: 'user', email: 'eve@other.test', emailVerified: true })
    await renderRoute('/marketplace')
    const list = await results()
    expect(within(list).getByRole('link', { name: 'Acme triage' })).toBeInTheDocument()
    expect(within(list).queryByText('Acme private')).not.toBeInTheDocument()
    expect(summary()).toHaveTextContent('Showing 1–1 of 1 workflow')

    cleanup()
    await renderRoute('/marketplace/acme-private')
    expect(await screen.findByRole('heading', { level: 1, name: 'Workflow not found' })).toBeInTheDocument()
  })

  it('FR485_private_invited: an invited account with a verified email sees the private listing; unverified, it doesn’t', async () => {
    seedPrivateListing(['Ana@Acme.test'], { slug: 'acme-private', title: 'Acme private' })
    signInAs({ systemRole: 'user', email: 'ana@acme.test', emailVerified: false })
    await renderRoute('/marketplace/acme-private')
    expect(await screen.findByRole('heading', { level: 1, name: 'Workflow not found' })).toBeInTheDocument()

    cleanup()
    const ana = authDb.users.find((u) => u.email === 'ana@acme.test')
    if (ana) ana.emailVerified = true
    await renderRoute('/marketplace/acme-private')
    expect(await screen.findByRole('heading', { level: 1, name: 'Acme private' })).toBeInTheDocument()
  })

  it('FR485_unlisted_not_browsed: an unlisted listing isn’t in browse', async () => {
    seedListing({ slug: 'hidden-one', title: 'Hidden one' }, { status: 'unlisted' })
    await openMarketplace()
    expect(await screen.findByRole('heading', { name: 'No workflows match' })).toBeInTheDocument()
  })

  it('FR485_search_params: the URL is parsed defensively', () => {
    expect(parseMarketplaceSearch({ search: '  crm ', filter: 'official', tag: 'CRM', page: '2' })).toEqual({
      search: 'crm',
      filter: 'official',
      tag: 'crm',
      page: 2,
    })
    expect(parseMarketplaceSearch({ filter: 'all', tag: 'bad tag', page: '0' })).toEqual({})
  })
})

describe('FR-480, FR-485: /marketplace/{slug}', () => {
  async function openListing(slug = 'acme-triage') {
    signInAs({ systemRole: 'user' })
    const utils = await renderRoute(`/marketplace/${slug}`)
    return { ...utils, user: userEvent.setup() }
  }

  it('FR480_detail: shows pipelines with public names, input schemas, gates, scope, “Sends data to” and secrets', async () => {
    seedListing()
    const { container, user } = await openListing()
    expect(await screen.findByRole('heading', { level: 1, name: 'Acme triage' })).toBeInTheDocument()
    const data = within(screen.getByRole('region', { name: 'Data and access' }))
    expect(data.getByText('Sends data to: api.acme.test')).toBeInTheDocument()
    expect(data.getByText('pack:acme-triage')).toBeInTheDocument()
    const pipelines = screen.getByRole('list', { name: 'Pipelines' })
    expect(within(pipelines).getByRole('heading', { level: 3, name: 'Triage a ticket' })).toBeInTheDocument()
    expect(within(pipelines).getByText('acme-triage.triage')).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Gates of Triage a ticket' })).getByText('Review')).toBeInTheDocument()
    await user.click(screen.getByText('Schema of Ticket'))
    expect(screen.getByRole('group', { name: 'Ticket schema' })).toHaveTextContent('"required"')
    const secrets = screen.getByRole('list', { name: 'Secrets' })
    expect(secrets).toHaveTextContent('CRM_TOKEN')
    expect(secrets).toHaveTextContent('Your app must give its own.')
    expect(secrets).toHaveTextContent('Sent only to api.acme.test.')
    expect(screen.getByRole('article', { name: 'About Acme triage' })).toHaveTextContent('Reads a ticket and tags it.')
    expect(document.title).toBe('Acme triage · Tevrin')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR485_versions: lists the versions highest first with their notes, marking a withdrawn one', async () => {
    seedListing()
    await openListing()
    const versions = await screen.findByRole('list', { name: 'Versions' })
    const items = within(versions).getAllByRole('listitem')
    expect(items[0]).toHaveTextContent('1.2.0')
    expect(within(versions).getByRole('article', { name: 'Release notes for 1.2.0' })).toHaveTextContent('Adds urgency.')
    expect(items[1]).toHaveTextContent('1.1.0')
    expect(items[1]).toHaveTextContent('Withdrawn')
  })

  it('FR485_use_in_app_no_apps: with no apps, the Use in an app panel offers to register one', async () => {
    seedListing()
    await openListing()
    const panel = await screen.findByRole('region', { name: 'Use in an app' })
    expect(await within(panel).findByRole('link', { name: 'Register an app' })).toHaveAttribute('href', '/apps/new')
  })

  it('FR480_unlisted: a listing reached by direct link while unlisted says so, and takes no new apps', async () => {
    seedListing({}, { status: 'unlisted' })
    signInAs({ systemRole: 'user' })
    seedApp({ name: 'Acme bot' })
    await renderRoute('/marketplace/acme-triage')
    expect(await screen.findByText('Unlisted')).toBeInTheDocument()
    const panel = screen.getByRole('region', { name: 'Use in an app' })
    expect(await within(panel).findByText("This workflow isn't accepting new apps.")).toBeInTheDocument()
    expect(within(panel).queryByRole('button', { name: 'Request access' })).not.toBeInTheDocument()
  })

  it('FR485_not_found: a listing the user may not see (404) shows the not-found state', async () => {
    await openListing('secret-pack')
    expect(await screen.findByRole('heading', { level: 1, name: 'Workflow not found' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to the marketplace' })).toHaveAttribute('href', '/marketplace')
  })
})
