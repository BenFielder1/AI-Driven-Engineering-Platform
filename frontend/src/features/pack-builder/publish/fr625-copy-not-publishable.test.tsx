import { screen, within } from '@testing-library/react'
import { describe, expect, it, onTestFinished } from 'vitest'

import { server } from '../../../mocks/server'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { errorMessage, errorMessages, toApiError } from '../../../lib/errors'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { officialPackMemberOf, userPackMemberOf } from '../pack-builder.test-utils'

describe('FR-625: copies can’t be published', () => {
  it('FR625_publish_page_says_why: a copy’s Publish page explains it can’t be published, with no publish controls', async () => {
    const listingReads: string[] = []
    const onRequest = ({ request }: { request: Request }) => {
      if (new URL(request.url).pathname.endsWith('/pack/listing')) {
        listingReads.push(request.method)
      }
    }
    server.events.on('request:start', onRequest)
    onTestFinished(() => {
      server.events.removeListener('request:start', onRequest)
    })
    const { project } = officialPackMemberOf('owner', { agents: [fixtures.agent('cv_writer')] }, { copy: true })
    await openEngine(`/engine/${project.id}/publish`)
    expect(await screen.findByRole('heading', { level: 2, name: "This copy can't be published" })).toBeInTheDocument()
    expect(screen.getByText(/This is an edited copy, so it can't be published\./)).toHaveTextContent(
      'a copy can\'t be published, listed or exported',
    )
    expect(screen.getByRole('link', { name: 'View the pack' })).toHaveAttribute('href', `/engine/${project.id}/pack`)
    expect(screen.queryByRole('button', { name: /publish/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Versions' })).not.toBeInTheDocument()
    // The listing (409 PACK_NOT_PUBLISHABLE for a copy) is never read, so no load error shows.
    expect(screen.queryByText("The listing couldn't load")).not.toBeInTheDocument()
    expect(listingReads).toEqual([])
  })

  it('FR625_following_official: a project following an official pack is told Tevrin publishes it and a copy can’t be published', async () => {
    const { project } = officialPackMemberOf('owner')
    await openEngine(`/engine/${project.id}/publish`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Official packs are published by Tevrin' })).toBeInTheDocument()
    expect(screen.getByText(/your copy can't be published either/)).toBeInTheDocument()
  })

  it('FR625_error_copy: PACK_NOT_PUBLISHABLE maps to the §6 copy', () => {
    expect(errorMessages.PACK_NOT_PUBLISHABLE).toBe("This is an edited copy, so it can't be published.")
    const error = toApiError({ errorCode: 'PACK_NOT_PUBLISHABLE', title: 'x' }, new Response(null, { status: 409 }))
    expect(errorMessage(error, 'publishVersion')).toBe("This is an edited copy, so it can't be published.")
  })

  it('FR626_listing_preview: an own pack’s Publish page previews the listing with the Pack page parts', async () => {
    const { project } = userPackMemberOf('owner', {
      pipelines: [fixtures.pipeline('triage', { title: 'Triage a ticket' })],
      page: { purpose: 'Answers support tickets.' },
    })
    await openEngine(`/engine/${project.id}/publish`)
    const preview = await screen.findByRole('region', { name: 'Listing preview' })
    expect(await within(preview).findByTestId('pack-sections')).toBeInTheDocument()
    expect(within(preview).getByRole('region', { name: 'Listing preview: Purpose' })).toHaveTextContent('Answers support tickets.')
    expect(within(preview).getByRole('region', { name: 'Listing preview: Pipelines' })).toHaveTextContent('Triage a ticket')
  })
})
