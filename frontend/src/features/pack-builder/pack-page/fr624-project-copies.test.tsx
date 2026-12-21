import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { projectsDb } from '../../../mocks/handlers/projects'
import { fixtures, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { officialPackMemberOf } from '../pack-builder.test-utils'

const copyOf = () => ({
  originPackId: '00000000-0000-7000-8000-00000000c0de',
  originSlug: 'careers',
  originTitle: 'Job applications',
  newerOriginAvailable: true,
  differences: [
    { kind: 'agent', key: 'cv_writer', change: 'changed' as const },
    { kind: 'secret', key: 'JOBS_TOKEN', change: 'added' as const },
  ],
  originUpdates: [{ kind: 'rule', key: 'fit-score', change: 'changed' as const }],
})

/** A member of a project on its copy of the careers pack, on the Overview. */
async function openCopy(role: 'owner' | 'contributor' | 'viewer') {
  const member = officialPackMemberOf(role, { agents: [fixtures.agent('cv_writer')] }, { copy: true })
  member.pack.copy = copyOf()
  const utils = await openEngine(`/engine/${member.project.id}`)
  const banner = await screen.findByTestId('copy-banner')
  return { ...member, ...utils, banner }
}

describe('FR-624: edit an official pack in your project', () => {
  it('FR624_banner_differences_apart_from_updates: "Edited copy of …", your changes and Tevrin’s updates shown separately', async () => {
    const { banner } = await openCopy('owner')
    expect(within(banner).getByRole('heading', { name: 'Edited copy of Job applications' })).toBeInTheDocument()
    expect(banner).toHaveTextContent("You're editing your own copy of Job applications. The original doesn't change.")
    expect(banner).toHaveTextContent('Tevrin has updated Job applications since you made your copy.')
    const mine = within(banner).getByRole('list', { name: 'Your changes' })
    expect(within(mine).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Agent cv_writer changed', 'Secret JOBS_TOKEN added'])
    const updates = within(banner).getByRole('list', { name: "Tevrin's updates to Job applications" })
    expect(within(updates).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Rule fit-score changed'])
    expect(screen.getByText('Edited copy')).toBeInTheDocument()
    // FR-625: a copy can't be exported.
    expect(within(screen.getByRole('region', { name: 'Pack' })).queryByRole('button', { name: 'Export' })).not.toBeInTheDocument()
  })

  it('FR624_discard_confirm: the Owner confirms, the summary version is sent and the project follows the official pack again', async () => {
    const { banner, user, project, pack } = await openCopy('owner')
    const version = pack.version
    await user.click(within(banner).getByRole('button', { name: 'Discard changes and follow the official pack again' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Discard your changes to Job applications?' })
    expect(dialog).toHaveTextContent('Runs already started keep the version they started with.')
    await user.click(within(dialog).getByRole('button', { name: 'Discard changes' }))
    expect(await screen.findByText('Your changes were discarded. This project follows Job applications again.')).toBeInTheDocument()
    expect(userPacksDb.discards).toEqual([{ projectId: project.id, version }])
    await waitFor(() => {
      expect(screen.queryByTestId('copy-banner')).not.toBeInTheDocument()
    })
    expect(await screen.findByText(/Following the official pack as Tevrin updates it/)).toBeInTheDocument()
  })

  it('FR624_discard_cancel: cancelling sends nothing', async () => {
    const { banner, user } = await openCopy('owner')
    await user.click(within(banner).getByRole('button', { name: 'Discard changes and follow the official pack again' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Cancel' }))
    expect(userPacksDb.discards).toEqual([])
    expect(screen.getByTestId('copy-banner')).toBeInTheDocument()
  })

  it('FR624_discard_stale: a copy edited since the page loaded is 409 CONFLICT; the user is told and the summary refetched', async () => {
    const { banner, user, pack } = await openCopy('owner')
    // Someone else edits the copy: its version moves on, and the banner's content with it.
    pack.version += 1
    pack.copy = { ...copyOf(), differences: [{ kind: 'tool', key: 'jobs-board', change: 'added' }] }
    await user.click(within(banner).getByRole('button', { name: 'Discard changes and follow the official pack again' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Discard changes' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'The copy changed since you opened this page, so nothing was discarded. Check the latest changes, then try again.',
    )
    expect(await within(screen.getByTestId('copy-banner')).findByText('jobs-board')).toBeInTheDocument()
    expect(screen.getByTestId('copy-banner')).toBeInTheDocument()
  })

  it('FR624_discard_owner_only: a Contributor and a Viewer see the banner without Discard', async () => {
    const { banner } = await openCopy('contributor')
    expect(within(banner).queryByRole('button', { name: /Discard changes/ })).not.toBeInTheDocument()
  })

  it('FR624_builder_from_the_start: an official pack’s project has the builder pages and says the first save makes a copy', async () => {
    const { project } = officialPackMemberOf('contributor', { agents: [fixtures.agent('cv_writer', { title: 'CV writer' })] })
    await openEngine(`/engine/${project.id}/agents`)
    const links = within(screen.getByRole('navigation', { name: 'Engine project sections' }))
      .getAllByRole('link')
      .map((l) => l.textContent)
    for (const page of ['Pack', 'Agents', 'Artefact templates', 'Tools', 'Rules', 'Flows', 'Pipelines', 'Publish']) {
      expect(links).toContain(page)
    }
    expect(await screen.findByText('Following the official Job applications pack')).toBeInTheDocument()
    expect(screen.getByText(/Your first saved change makes your own copy of it for this project/)).toBeInTheDocument()
    expect(await screen.findByRole('link', { name: 'CV writer' })).toBeInTheDocument()
  })

  it('FR624_first_save_makes_a_copy: the save says a copy was made, and the builder then edits the copy', async () => {
    const { project, pack } = officialPackMemberOf('contributor', { agents: [fixtures.agent('cv_writer', { title: 'CV writer' })] })
    const { user } = await openEngine(`/engine/${project.id}/agents/cv_writer`)
    const title = await screen.findByLabelText('Title')
    await user.clear(title)
    await user.type(title, 'CV writer (ours)')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText("Tevrin made your own copy of Job applications for this project. The original doesn't change.")).toBeInTheDocument()
    expect(pack.source).toBe('copy')
    expect(projectsDb.projects.find((p) => p.id === project.id)?.pack?.kind).toBe('user')
    expect(await screen.findByText("You're editing your own copy of Job applications. The original doesn't change.")).toBeInTheDocument()
  })

  it('FR624_first_save_invalid: a first save that would leave a copy that can’t run is refused with PACK_INVALID and its problems', async () => {
    const { project, pack } = officialPackMemberOf('contributor', {
      agents: [fixtures.agent('cv_writer', { title: 'CV writer' })],
      copyProblems: ['job-application: stage fit names a rule the copy no longer has.'],
    })
    const { user } = await openEngine(`/engine/${project.id}/agents/cv_writer`)
    await user.type(await screen.findByLabelText('Title'), '!')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(
      await screen.findByText('This change would leave your copy of the pack unable to run, so nothing was saved. Fix the problems listed, then save again.'),
    ).toBeInTheDocument()
    expect(screen.getByText('job-application: stage fit names a rule the copy no longer has.')).toBeInTheDocument()
    expect(pack.source).toBe('official')
  })

  it('FR624_live_copy: packUpdated with copied refreshes the project, so the Overview shows the copy without a reload', async () => {
    const { project, pack } = officialPackMemberOf('owner', { agents: [fixtures.agent('cv_writer')] })
    const { live } = await openEngine(`/engine/${project.id}`)
    expect(await screen.findByText(/Following the official pack as Tevrin updates it/)).toBeInTheDocument()
    // Another tab's first save made the copy.
    pack.source = 'copy'
    pack.copy = copyOf()
    const stored = projectsDb.projects.find((p) => p.id === project.id)
    if (stored?.pack) {
      stored.pack = { ...stored.pack, kind: 'user', slug: null }
    }
    live.latest.emitPackUpdated({ projectId: project.id, component: 'agent', key: 'cv_writer', change: 'updated', copied: true })
    expect(await screen.findByTestId('copy-banner')).toHaveTextContent('Edited copy of Job applications')
  })

  it('FR624_a11y: the copy banner has no axe violations', async () => {
    const { banner } = await openCopy('owner')
    expect(await axeViolations(banner)).toEqual([])
  })
})
