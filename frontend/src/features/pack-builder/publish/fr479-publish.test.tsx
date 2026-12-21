import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { marketDb, seedListing, seedPublishing } from '../../../mocks/handlers/marketplace'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { nextVersion, parseEmails, parseTags, slugProblem, suggestSlug, tagsProblem, versionProblem } from './publish-model'

const triage = () => fixtures.pipeline('triage', { title: 'Triage a ticket' })
const region = (name: string) => within(screen.getByRole('region', { name }))

/** An Owner (default) of a user pack, on its Publish page. */
async function openPublish(role: 'owner' | 'contributor' | 'viewer' = 'owner', content: Parameters<typeof userPackMemberOf>[1] = {}) {
  const member = userPackMemberOf(role, { pipelines: [triage()], ...content })
  const utils = await openEngine(`/engine/${member.project.id}/publish`)
  await screen.findByRole('heading', { level: 2, name: 'Publish' })
  await screen.findByRole('region', { name: 'Versions' })
  // The listing is read after the pack (FR-625), so wait for the Owner's form before acting on it.
  if (role === 'owner') {
    await screen.findByRole('button', { name: 'Publish version' })
  }
  return { ...member, ...utils }
}

/** Marks a user pack as already published at `version` with the slug `acme-triage`. */
function published(pack: ReturnType<typeof userPackMemberOf>['pack'], version = '1.2.0', status: 'listed' | 'unlisted' | 'withdrawn' = 'listed') {
  pack.slug = 'acme-triage'
  return seedPublishing(pack, (state) => {
    state.versions = [
      { id: 'v1', version, state: 'published', contentHash: 'sha256:1', notes: 'First **release**.', publishedBy: null, publishedByName: 'Ana', publishedAt: '2026-12-01T10:00:00Z' },
    ]
    state.publishedAt = pack.version
    state.listing = { ...state.listing, slug: 'acme-triage', exists: true, status, version: 3, latestVersion: version }
  })
}

describe('FR-479: publish a version', () => {
  it('FR479_first_publish: an Owner sets the address and publishes 1.0.0; the state becomes Listed', async () => {
    const { project, pack, user, container } = await openPublish()
    expect(screen.getAllByText('Not published yet').length).toBeGreaterThan(0)
    const address = screen.getByLabelText('Address')
    expect(address).toHaveValue('triage-desk')
    expect(screen.getByLabelText('Version')).toHaveValue('1.0.0')
    await user.clear(address)
    await user.type(address, 'acme-triage')
    await user.type(screen.getByLabelText('Release notes (optional)'), 'First release.')
    await user.click(screen.getByRole('button', { name: 'Publish version' }))
    expect(await region('Versions').findByText('1.0.0')).toBeInTheDocument()
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/versions`)[0]?.body).toEqual({
      version: '1.0.0',
      notes: 'First release.',
      slug: 'acme-triage',
    })
    expect(pack.slug).toBe('acme-triage')
    await waitFor(() => {
      expect(screen.queryByLabelText('Address')).not.toBeInTheDocument()
    })
    expect(screen.getByRole('link', { name: 'View it in the marketplace' })).toHaveAttribute('href', '/marketplace/acme-triage')
    expect(screen.getByLabelText('Version')).toHaveValue('1.0.1')
    expect(document.title).toBe('Publish · Triage desk · Tevrin')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR479_version_not_greater: 1.2.0 or 1.1.9 after 1.2.0 is VERSION_NOT_GREATER under the version; 1.2 is caught first', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    published(member.pack)
    member.pack.version += 1
    const { user } = await openEngine(`/engine/${member.project.id}/publish`)
    const version = await screen.findByLabelText('Version')
    expect(screen.queryByLabelText('Address')).not.toBeInTheDocument()
    await user.clear(version)
    await user.type(version, '1.1.9')
    await user.click(screen.getByRole('button', { name: 'Publish version' }))
    expect(await screen.findByText('The version must be greater than every version already published or withdrawn.')).toBeInTheDocument()
    expect(version).toHaveAttribute('aria-invalid', 'true')
    await user.clear(version)
    await user.type(version, '1.2')
    await user.click(screen.getByRole('button', { name: 'Publish version' }))
    expect(await screen.findByText('Enter the version as MAJOR.MINOR.PATCH, for example 1.2.0.')).toBeInTheDocument()
    expect(requestsTo('POST', `/api/engine-projects/${member.project.id}/pack/versions`)).toHaveLength(1)
  })

  it('FR479_unchanged: publishing an unchanged draft is 409 CONFLICT with its own copy', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    published(member.pack)
    const { user } = await openEngine(`/engine/${member.project.id}/publish`)
    await user.click(await screen.findByRole('button', { name: 'Publish version' }))
    expect(await screen.findByText('Nothing has changed since the latest published version. Change the pack, then publish.')).toBeInTheDocument()
  })

  it('FR479_slug_taken_and_invalid: a reserved slug is PACK_SLUG_TAKEN under the field; a bad slug is caught before sending', async () => {
    const { user } = await openPublish()
    const address = screen.getByLabelText('Address')
    await user.clear(address)
    await user.type(address, 'acme--triage')
    await user.click(screen.getByRole('button', { name: 'Publish version' }))
    expect(await screen.findByText(/Use 3–40 lower-case letters/)).toBeInTheDocument()
    await user.clear(address)
    await user.type(address, 'coach')
    await user.click(screen.getByRole('button', { name: 'Publish version' }))
    expect(await screen.findByText('That name is taken. Choose another.')).toBeInTheDocument()
    expect(address).toHaveAttribute('aria-invalid', 'true')
  })

  it('FR479_pack_invalid: a pack with errors is PACK_INVALID, with a link to the pipelines', async () => {
    const { project, user } = await openPublish('owner', { diagnostics: ['DEF_PARSE: bad'] })
    await user.click(screen.getByRole('button', { name: 'Publish version' }))
    expect(await screen.findByText("Fix the pipeline's errors first.")).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Check the pipelines' })).toHaveAttribute('href', `/engine/${project.id}/pipelines`)
  })

  it('FR479_viewer_read_only: a Viewer sees versions and listing but no form, invite list or withdraw', async () => {
    const member = userPackMemberOf('viewer', { pipelines: [triage()] })
    published(member.pack)
    await openEngine(`/engine/${member.project.id}/publish`)
    expect(await within(await screen.findByRole('region', { name: 'Versions' })).findByText('1.2.0')).toBeInTheDocument()
    expect(screen.getByText('Only project Owners publish versions, edit the listing and manage invites.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Publish version' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Withdraw/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Invite list' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save listing' })).not.toBeInTheDocument()
    expect(region('Listing').getByText('Listed')).toBeInTheDocument()
    expect(requestsTo('GET', `/api/engine-projects/${member.project.id}/pack/invites`)).toHaveLength(0)
  })

  it('FR479_model: versions, slugs, tags and emails', () => {
    expect(versionProblem('1.2.0')).toBeNull()
    expect(versionProblem('1.2')).not.toBeNull()
    expect(versionProblem('01.2.0')).not.toBeNull()
    expect(slugProblem('acme-triage')).toBeNull()
    for (const bad of ['Acme', 'ab', 'acme--triage', 'acme-']) {
      expect(slugProblem(bad), bad).not.toBeNull()
    }
    expect(suggestSlug('Triage desk!')).toBe('triage-desk')
    expect(nextVersion([])).toBe('1.0.0')
    expect(parseTags('CRM, support, crm, ')).toEqual(['crm', 'support'])
    expect(tagsProblem(['a', 'b', 'c', 'd', 'e', 'f'])).toBe('Use at most 5 tags.')
    expect(parseEmails('Ana@Acme.test, raj@acme.test\nana@acme.test; nope')).toEqual({ emails: ['Ana@Acme.test', 'raj@acme.test'], invalid: ['nope'] })
  })
})

describe('FR-481: withdraw', () => {
  it('FR481_withdraw_version: an Owner withdraws one version after confirming', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    published(member.pack)
    const { user } = await openEngine(`/engine/${member.project.id}/publish`)
    await user.click(await screen.findByRole('button', { name: 'Withdraw version 1.2.0' }))
    const dialog = await screen.findByRole('alertdialog')
    expect(dialog).toHaveTextContent('New runs of this version are refused.')
    await user.click(within(dialog).getByRole('button', { name: 'Withdraw version' }))
    expect(await region('Versions').findByText('Withdrawn')).toBeInTheDocument()
    // Its Withdraw button has gone: focus stays on the version's row.
    await waitFor(() => {
      // FR-564: versions are the shared table, so focus lands on the version's state cell (was its list item).
      expect(region('Versions').getByText('Withdrawn').closest('[data-focus-key]')).toHaveFocus()
    })
  })

  it('FR481_withdraw_restore: withdrawing the pack (confirmed) shows Withdrawn; restoring brings it back unlisted', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    published(member.pack)
    const { user } = await openEngine(`/engine/${member.project.id}/publish`)
    await user.click(await screen.findByRole('button', { name: 'Withdraw pack' }))
    let dialog = await screen.findByRole('alertdialog')
    expect(dialog).toHaveTextContent('every app loses access')
    await user.click(within(dialog).getByRole('button', { name: 'Withdraw pack' }))
    expect(await screen.findByRole('button', { name: 'Restore pack' })).toBeInTheDocument()
    expect(screen.getAllByText('Withdrawn').length).toBeGreaterThan(0)
    expect(screen.queryByRole('button', { name: 'Save listing' })).not.toBeInTheDocument()
    expect(screen.getByText('Restore the pack to edit its listing.')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Restore pack' }))
    dialog = await screen.findByRole('alertdialog')
    expect(dialog).toHaveTextContent('It comes back unlisted.')
    await user.click(within(dialog).getByRole('button', { name: 'Restore pack' }))
    expect(await screen.findByRole('button', { name: 'Withdraw pack' })).toBeInTheDocument()
    expect(screen.getAllByText('Unlisted').length).toBeGreaterThan(0)
    expect(screen.getByLabelText('Status')).toHaveValue('unlisted')
  })

  it('FR481_no_withdraw_before_publish: the Withdraw section shows only once published', async () => {
    await openPublish()
    expect(screen.queryByRole('button', { name: 'Withdraw pack' })).not.toBeInTheDocument()
  })
})

describe('FR-480: the listing editor', () => {
  it('FR480_save: an Owner saves visibility, status, summary, description and tags', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    published(member.pack)
    const { user } = await openEngine(`/engine/${member.project.id}/publish`)
    const listing = await screen.findByRole('form', { name: 'Listing' })
    await user.click(within(listing).getByLabelText('Public'))
    await user.selectOptions(within(listing).getByLabelText('Status'), 'unlisted')
    await user.type(within(listing).getByLabelText('Summary'), 'Sorts tickets.')
    await user.type(within(listing).getByLabelText('Description'), '# Triage')
    await user.type(within(listing).getByLabelText('Tags'), 'Support, crm')
    await user.click(within(listing).getByRole('button', { name: 'Save listing' }))
    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${member.project.id}/pack/listing`)[0]?.body).toEqual({
        visibility: 'public',
        status: 'unlisted',
        summary: 'Sorts tickets.',
        description: '# Triage',
        tags: ['support', 'crm'],
        version: 3,
      })
    })
    expect(await screen.findByText('Listing saved.')).toBeInTheDocument()
  })

  it('FR480_validation: more than 5 tags is caught before sending', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    published(member.pack)
    const { user } = await openEngine(`/engine/${member.project.id}/publish`)
    const listing = await screen.findByRole('form', { name: 'Listing' })
    await user.type(within(listing).getByLabelText('Tags'), 'a, b, c, d, e, f')
    await user.click(within(listing).getByRole('button', { name: 'Save listing' }))
    expect((await within(listing).findAllByText('Use at most 5 tags.')).length).toBeGreaterThan(0)
    expect(requestsTo('PUT', `/api/engine-projects/${member.project.id}/pack/listing`)).toHaveLength(0)
  })

  it('FR480_conflict: a stale listing (409) offers a reload', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    const state = published(member.pack)
    const { user } = await openEngine(`/engine/${member.project.id}/publish`)
    const listing = await screen.findByRole('form', { name: 'Listing' })
    state.listing = { ...state.listing, version: 9, summary: 'Changed elsewhere' }
    await user.type(within(listing).getByLabelText('Summary'), 'Mine')
    await user.click(within(listing).getByRole('button', { name: 'Save listing' }))
    expect(await screen.findByText('Someone else changed the listing at the same time. Reload it and try again.')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Reload the listing' }))
    expect(await within(listing).findByDisplayValue('Changed elsewhere')).toBeInTheDocument()
  })

  it('FR480_preview: the derived detail shows the pipelines’ public names', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    published(member.pack).listing.detail = {
      scope: 'pack:acme-triage',
      pipelines: [{ id: 'acme-triage.triage', key: 'triage', title: 'Triage a ticket', inputs: [], gates: [] }],
      hosts: [],
      sendsDataTo: null,
      secrets: [],
    }
    seedListing()
    await openEngine(`/engine/${member.project.id}/publish`)
    const preview = await screen.findByRole('region', { name: 'What the listing shows' })
    expect(within(preview).getByText('acme-triage.triage')).toBeInTheDocument()
    expect(within(preview).getByText('Doesn’t send data to any outside host.')).toBeInTheDocument()
    expect(marketDb.listings).toHaveLength(1)
  })
})

describe('FR-482: the invite list', () => {
  it('FR482_add_several_remove: an Owner adds several addresses at once and removes one after confirming', async () => {
    const { project, user } = await openPublish()
    const invites = await screen.findByRole('region', { name: 'Invite list' })
    expect(within(invites).getByText('0 of 200 addresses invited')).toBeInTheDocument()
    await user.type(within(invites).getByLabelText('Email addresses'), 'ana@acme.test, raj@acme.test{Enter}Ana@acme.test')
    await user.click(within(invites).getByRole('button', { name: 'Invite' }))
    const list = await within(invites).findByRole('list', { name: 'Invited addresses' })
    expect(within(list).getAllByRole('listitem')).toHaveLength(2)
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/invites`)[0]?.body).toEqual({ emails: ['ana@acme.test', 'raj@acme.test'] })
    expect(within(invites).getByText('2 of 200 addresses invited')).toBeInTheDocument()

    await user.click(within(list).getByRole('button', { name: 'Remove raj@acme.test' }))
    const dialog = await screen.findByRole('alertdialog')
    expect(dialog).toHaveTextContent('their apps lose access to it at once')
    await user.click(within(dialog).getByRole('button', { name: 'Remove' }))
    await waitFor(() => {
      expect(within(invites).getByText('1 of 200 addresses invited')).toBeInTheDocument()
    })
    // The removed row's button is gone: focus moves to the neighbouring address's Remove button, not to <body>.
    await waitFor(() => {
      expect(within(invites).getByRole('button', { name: 'Remove ana@acme.test' })).toHaveFocus()
    })

    // Removing the last address leaves no list: focus goes to the invite box.
    await user.click(within(invites).getByRole('button', { name: 'Remove ana@acme.test' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Remove' }))
    await waitFor(() => {
      expect(within(invites).getByLabelText('Email addresses')).toHaveFocus()
    })
  })

  it('FR482_invalid: a piece that isn’t an address is named and nothing is sent', async () => {
    const { project, user } = await openPublish()
    const invites = await screen.findByRole('region', { name: 'Invite list' })
    await user.type(within(invites).getByLabelText('Email addresses'), 'ana@acme.test, not-an-email')
    await user.click(within(invites).getByRole('button', { name: 'Invite' }))
    expect(await within(invites).findByText('This isn’t an email address: not-an-email.')).toBeInTheDocument()
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/invites`)).toHaveLength(0)
  })

  it('FR482_public_note: a public listing says the invite list has no effect', async () => {
    const member = userPackMemberOf('owner', { pipelines: [triage()] })
    const state = published(member.pack)
    state.listing = { ...state.listing, visibility: 'public' }
    await openEngine(`/engine/${member.project.id}/publish`)
    expect(await screen.findByText('The listing is public')).toBeInTheDocument()
  })
})
