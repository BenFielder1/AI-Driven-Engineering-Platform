import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { problem } from '../../../mocks/handlers/problem'
import { fixtures, nextVersion, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { currentHref } from '../../../test/render'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { placeholdersOf, renderPreview } from './prompt-preview'

const writer = () => fixtures.agent('writer', { title: 'Writer', promptVersion: 3 })
const triage = () => fixtures.pipeline('triage', { title: 'Triage' })

describe('FR-453: agents', ROUTE_TESTS, () => {
  it('FR453_list: lists the pack agents with their prompt version, and the builder nav shows for a user pack', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [writer()] })
    await openEngine(`/engine/${project.id}/agents`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Agents' })).toBeInTheDocument()
    const list = await screen.findByRole('list', { name: 'Agents' })
    expect(within(list).getByRole('link', { name: 'Writer' })).toHaveAttribute('href', `/engine/${project.id}/agents/writer`)
    // FR-569: the agents are role cards, so the prompt version reads "Prompt version v3" (was "prompt version 3").
    expect(list).toHaveTextContent(/Prompt version\s*v3/)
    expect(screen.getByRole('link', { name: 'New agent' })).toHaveAttribute('href', `/engine/${project.id}/agents?new=1`)
    expect(screen.getByRole('button', { name: 'Upload an agent' })).toBeInTheDocument()
    const nav = screen.getByRole('navigation', { name: 'Engine project sections' })
    expect(within(nav).getAllByRole('link').map((l) => l.textContent)).toEqual([
      'Overview',
      'Runs',
      'Project artifacts',
      // FR-626 (1.1.0): every pack has a Pack page.
      'Pack',
      'Settings',
      'Agents',
      'Artefact templates',
      'Tools',
      'Rules',
      'Flows',
      'Pipelines',
      'Publish',
    ])
    expect(document.title).toBe('Agents · Triage desk · Tevrin')
  })

  it('FR453_empty_and_error: an empty pack offers New agent; a load error shows a retry', async () => {
    const { project } = userPackMemberOf('owner')
    await openEngine(`/engine/${project.id}/agents`)
    expect(await screen.findByText('No agents yet')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'New agent' })).toBeInTheDocument()

    cleanup()
    server.use(http.get('*/api/engine-projects/:id/pack/agents', () => problem(500, 'UPSTREAM_ERROR', 'Boom')))
    const second = userPackMemberOf('owner')
    await openEngine(`/engine/${second.project.id}/agents`)
    expect(await screen.findByText("The agents couldn't load")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument()
  })

  it('FR453_viewer_read_only: a Viewer sees the agents and the prompt, with no New, Upload, Save or Delete', async () => {
    const { project } = userPackMemberOf('viewer', { agents: [writer()] })
    await openEngine(`/engine/${project.id}/agents`)
    await screen.findByRole('list', { name: 'Agents' })
    expect(screen.getByText(/You can view this pack but not change it/)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'New agent' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Upload an agent' })).not.toBeInTheDocument()

    cleanup()
    await openEngine(`/engine/${project.id}/agents/writer`)
    expect(await screen.findByLabelText('Prompt')).toHaveAttribute('readonly')
    expect(screen.getByLabelText('Title')).toHaveAttribute('readonly')
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument()
  })

  it('FR453_prompt_version: saving a changed prompt sends the version token and the agent is at the next prompt version', async () => {
    const agent = writer()
    const { project } = userPackMemberOf('contributor', { agents: [agent], pipelines: [triage()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    const prompt = await screen.findByLabelText('Prompt')
    expect(screen.getByText('Prompt version 3')).toBeInTheDocument()
    // FR-453: the pipelines that use it.
    expect(within(await screen.findByRole('list', { name: 'Used by' })).getByRole('link', { name: 'Triage' })).toHaveAttribute(
      'href',
      `/engine/${project.id}/pipelines/triage`,
    )
    await user.type(prompt, ' Be brief.')
    expect(screen.getByText('Saving makes it version 4.')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Prompt version 4')).toBeInTheDocument()
    const put = requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)
    expect(put).toHaveLength(1)
    expect(put[0]?.body).toMatchObject({ title: 'Writer', version: agent.version, prompt: `${agent.prompt} Be brief.` })
  })

  it('FR453_conflict_reload: a stale save offers Reload, which loads the latest and keeps the typed prompt to copy', async () => {
    const { project, pack } = userPackMemberOf('contributor', { agents: [writer()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    const prompt = await screen.findByLabelText('Prompt')
    // Another browser saves first.
    pack.agents = [{ ...writer(), prompt: 'Their prompt.', promptVersion: 4, version: nextVersion() }]
    await user.clear(prompt)
    await user.type(prompt, 'My prompt.')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Someone else changed this agent')).toBeInTheDocument()
    expect(screen.getByLabelText('Prompt')).toHaveValue('My prompt.')
    await user.click(screen.getByRole('button', { name: 'Reload' }))
    await waitFor(() => {
      expect(screen.getByLabelText('Prompt')).toHaveValue('Their prompt.')
    })
    expect(screen.getByText('Your unsaved changes')).toBeInTheDocument()
    expect(screen.getByText('My prompt.')).toBeInTheDocument()
  })

  it('FR453_prompt_preview: fills the placeholders with sample inputs and names the required ones still empty', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [writer()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    const preview = await screen.findByRole('region', { name: 'Preview with sample inputs' })
    expect(within(preview).getByText('No sample yet for {{BRIEF}}.')).toBeInTheDocument()
    await user.type(within(preview).getByLabelText('Sample {{BRIEF}}'), 'Launch post')
    expect(within(preview).getByText('Write from Launch post.')).toBeInTheDocument()
    expect(within(preview).getByText('Notes:')).toBeInTheDocument()
    expect(within(preview).queryByText(/No sample yet/)).not.toBeInTheDocument()
  })

  it('FR453_create: New agent posts the key and opens its editor; a taken key shows on the key field', async () => {
    const { project } = userPackMemberOf('owner', { agents: [writer()] })
    const { user, router } = await openEngine(`/engine/${project.id}/agents?new=1`)
    expect(await screen.findByRole('heading', { level: 2, name: 'New agent' })).toBeInTheDocument()
    await user.type(screen.getByLabelText('Key'), 'writer')
    await user.type(screen.getByLabelText('Title'), 'Second writer')
    await user.type(screen.getByLabelText('Prompt'), 'Write.')
    await user.click(screen.getByRole('button', { name: 'Create agent' }))
    expect(await screen.findByRole('link', { name: "'writer' is already used in this pack." })).toHaveAttribute('href', '#agent-key')

    await user.clear(screen.getByLabelText('Key'))
    await user.type(screen.getByLabelText('Key'), 'editor')
    await user.click(screen.getByRole('button', { name: 'Create agent' }))
    await waitFor(() => {
      expect(currentHref(router)).toBe(`/engine/${project.id}/agents/editor`)
    })
    expect(userPacksDb.packs[0]?.agents.map((a) => a.key)).toEqual(['editor', 'writer'])
  })

  it('FR453_delete_in_use: deleting an agent a pipeline uses says which pipeline', async () => {
    const { project } = userPackMemberOf('owner', { agents: [writer()], pipelines: [triage()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    await user.click(await screen.findByRole('button', { name: 'Delete' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    expect(await screen.findByText('writer is used by triage. Remove it there first.')).toBeInTheDocument()
  })

  it('FR453_a11y: the list and the editor have no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [writer()] })
    const list = await openEngine(`/engine/${project.id}/agents`)
    await screen.findByRole('list', { name: 'Agents' })
    expect(await axeViolations(list.container)).toEqual([])
    cleanup()
    const editor = await openEngine(`/engine/${project.id}/agents/writer`)
    await screen.findByLabelText('Prompt')
    expect(await axeViolations(editor.container)).toEqual([])
  })
})

describe('FR-453: prompt preview rules', () => {
  it('FR453_placeholders: each name once, required wins over optional, the engine grammar only', () => {
    expect(placeholdersOf('{{A?}} {{B}} {{A}} {{lower}} {{C_2?}}')).toEqual([
      { name: 'A', optional: false },
      { name: 'B', optional: false },
      { name: 'C_2', optional: true },
    ])
  })

  it('FR453_render: optional placeholders render empty, required ones stay and are listed, the user marker splits', () => {
    expect(renderPreview('Hi {{NAME}} {{X?}}\n<!-- user -->\nGo {{GOAL}}', { NAME: 'Ada', GOAL: ' ' })).toEqual({
      system: 'Hi Ada',
      user: 'Go {{GOAL}}',
      missing: ['GOAL'],
    })
    expect(renderPreview('Plain', {})).toEqual({ system: 'Plain', user: null, missing: [] })
  })
})
