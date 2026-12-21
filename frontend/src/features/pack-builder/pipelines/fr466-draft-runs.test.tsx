import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it } from 'vitest'

import { installRunControlMocks } from '../../../engine/run-control/pipeline-harness.test-utils'
import { runControlDb } from '../../../mocks/handlers/engine-run-control'
import { fixtures, nextVersion } from '../../../mocks/handlers/user-pack-store'
import { userPackDraftHandlers } from '../../../mocks/handlers/user-packs'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { engineMemberOf, openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

beforeEach(() => {
  installRunControlMocks()
  server.use(...userPackDraftHandlers)
})

const triage = () => fixtures.pipeline('triage', { title: 'Triage' })
const digest = () => fixtures.pipeline('digest', { title: 'Digest' })

async function openStartRun(projectId: string) {
  const utils = await openEngine(`/engine/${projectId}`)
  await utils.user.click(await within(await screen.findByRole('region', { name: 'Next step' })).findByRole('button', { name: 'Start run' }))
  const dialog = await screen.findByRole('dialog', { name: 'Start a run' })
  return { ...utils, dialog: within(dialog) }
}

describe('FR-466: draft runs of a user pack', () => {
  it('FR466_start_run_offers_drafts: Start run offers the pack pipelines that compile, not the registry or a broken one', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [fixtures.agent('writer')], pipelines: [triage(), digest()], broken: ['digest'] })
    const { dialog } = await openStartRun(project.id)
    expect(dialog.getByRole('combobox', { name: 'Pipeline' })).toHaveDisplayValue('Triage')
    expect(dialog.getAllByRole('option').map((o) => o.textContent)).not.toContain('Impulse coaching')
    expect(dialog.queryByRole('option', { name: 'Digest' })).not.toBeInTheDocument()
    // The draft's definition is read through the project, so its input form renders.
    expect(await dialog.findByRole('textbox', { name: 'Summary' })).toBeInTheDocument()
  })

  it('FR466_pack_invalid: a draft run of a pack with errors shows the diagnostics', async () => {
    const { project } = userPackMemberOf('contributor', {
      pipelines: [triage()],
      diagnostics: ["triage: stage 'draft' uses agent 'writer', which the pack doesn't have."],
    })
    const { dialog, user } = await openStartRun(project.id)
    await dialog.findByRole('textbox', { name: 'Summary' })
    await user.click(dialog.getByRole('button', { name: 'Start run' }))
    expect(await dialog.findByText(/stage 'draft' uses agent 'writer', which the pack doesn't have\./)).toBeInTheDocument()
    expect(runControlDb.lastStart).toBeNull()
  })

  it('FR466_overview_lists_runnable: the pack card says what Start run offers, or why it offers nothing', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [triage()] })
    await openEngine(`/engine/${project.id}`)
    expect(await within(await screen.findByRole('region', { name: 'Pack' })).findByText('Start run offers: Triage')).toBeInTheDocument()

    cleanup()
    const empty = userPackMemberOf('contributor')
    await openEngine(`/engine/${empty.project.id}`)
    expect(await within(await screen.findByRole('region', { name: 'Pack' })).findByText('Add a pipeline to run this pack.')).toBeInTheDocument()
  })
})

describe('FR-466: pipelines of a user pack', () => {
  it('FR466_pipelines_list: lists the pack pipelines with whether Start run offers them', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [triage(), digest()], broken: ['digest'] })
    await openEngine(`/engine/${project.id}/pipelines`)
    const list = await screen.findByRole('list', { name: 'Pipelines' })
    expect(within(list).getByRole('link', { name: 'Triage' })).toHaveAttribute('href', `/engine/${project.id}/pipelines/triage`)
    expect(within(list).getByRole('link', { name: 'Digest' })).toBeInTheDocument()
  })

  it('FR466_pipeline_editor: edits the YAML, shows whether it compiles, and saves with the version token', async () => {
    const pipeline = triage()
    const { project } = userPackMemberOf('contributor', { pipelines: [pipeline] })
    const { user } = await openEngine(`/engine/${project.id}/pipelines/triage`)
    const yaml = await screen.findByLabelText('Definition (YAML)')
    expect(await screen.findByText('Compiles: Start run offers it')).toBeInTheDocument()
    await user.type(yaml, '# reviewed')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/pipelines/triage`)).toHaveLength(1)
    })
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/pipelines/triage`)[0]?.body).toMatchObject({
      version: pipeline.version,
      yaml: `${pipeline.yaml ?? ''}# reviewed`,
    })
  })

  it('FR466_pipeline_states: a broken pipeline says Start run skips it; a Viewer reads it; a stale save offers Reload', async () => {
    const viewer = userPackMemberOf('viewer', { pipelines: [triage()], broken: ['triage'] })
    await openEngine(`/engine/${viewer.project.id}/pipelines/triage`)
    expect(await screen.findByLabelText('Definition (YAML)')).toHaveAttribute('readonly')
    expect(await screen.findByText("Has errors: Start run doesn't offer it")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument()

    cleanup()
    const writer = userPackMemberOf('contributor', { pipelines: [triage()] })
    const { user } = await openEngine(`/engine/${writer.project.id}/pipelines/triage`)
    await screen.findByLabelText('Definition (YAML)')
    writer.pack.pipelines = [{ ...triage(), version: nextVersion() }]
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Someone else changed this pipeline')).toBeInTheDocument()
  })

  it('FR466_FR624_official_pack_builder: a builder route of an official pack project is the builder, following the official pack', async () => {
    // 1.1.0 FR-624 amends FR-451: official packs have the builder pages; the first saved change makes a project copy.
    const { project } = engineMemberOf('owner')
    await openEngine(`/engine/${project.id}/agents`)
    expect(await screen.findByText('Following the official Coach pack')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Artefact templates' })).toHaveAttribute('href', `/engine/${project.id}/templates`)
  })

  it('FR466_a11y: the pipeline editor has no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [triage()] })
    const { container } = await openEngine(`/engine/${project.id}/pipelines/triage`)
    await screen.findByText('Compiles: Start run offers it')
    expect(await axeViolations(container)).toEqual([])
  })
})
