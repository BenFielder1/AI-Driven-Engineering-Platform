import { screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

import { problem } from '../../mocks/handlers/problem'
import { fixtures, userPacksDb } from '../../mocks/handlers/user-pack-store'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { openEngine } from '../engine-projects/project/engine-project.test-utils'
import { packFile, userPackMemberOf } from './pack-builder.test-utils'

const agentFile = (key: string, title: string) => packFile(`${key}.md`, `---\ntitle: ${title}\n---\nWrite from {{BRIEF}}.`)
const packRegion = () => screen.findByRole('region', { name: 'Pack' })

let clicked: string[] = []
beforeEach(() => {
  clicked = []
  // jsdom has no object URLs or downloads: record the download instead.
  URL.createObjectURL = vi.fn(() => 'blob:pack')
  URL.revokeObjectURL = vi.fn()
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    clicked.push(this.download)
  })
})
afterEach(() => {
  vi.restoreAllMocks()
})

async function openImport(projectId: string) {
  const utils = await openEngine(`/engine/${projectId}`)
  await utils.user.click(within(await packRegion()).getByRole('button', { name: 'Import' }))
  const dialog = await screen.findByRole('dialog', { name: 'Import into this pack' })
  return { ...utils, dialog }
}

describe('FR-462: import and export', () => {
  it('FR462_overview_card: the Overview shows the own pack, its components linked to the builder, Export and Import', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [fixtures.agent('writer')], pipelines: [fixtures.pipeline('triage')] })
    await openEngine(`/engine/${project.id}`)
    const pack = await packRegion()
    expect(await within(pack).findByRole('link', { name: '1 agents' })).toHaveAttribute('href', `/engine/${project.id}/agents`)
    expect(within(pack).getByRole('link', { name: '1 pipelines' })).toHaveAttribute('href', `/engine/${project.id}/pipelines`)
    expect(within(pack).getByText('Not published')).toBeInTheDocument()
    expect(within(pack).getByRole('button', { name: 'Export' })).toBeInTheDocument()
    expect(within(pack).getByRole('button', { name: 'Import' })).toBeInTheDocument()
  })

  it('FR462_export: Export downloads the pack zip under the name the API gives', async () => {
    const { project } = userPackMemberOf('viewer')
    const { user } = await openEngine(`/engine/${project.id}`)
    const pack = await packRegion()
    // A Viewer exports but can't import.
    expect(within(pack).queryByRole('button', { name: 'Import' })).not.toBeInTheDocument()
    await user.click(await within(pack).findByRole('button', { name: 'Export' }))
    await waitFor(() => {
      expect(clicked).toEqual(['triage-pack.zip'])
    })
    expect(userPacksDb.exports).toBe(1)
    expect(await screen.findByText('Exported triage-pack.zip.')).toBeInTheDocument()
  })

  it('FR462_import_problems: a refused upload lists every problem and changes nothing', async () => {
    const { project, pack } = userPackMemberOf('contributor')
    const { user, dialog } = await openImport(project.id)
    await user.upload(within(dialog).getByLabelText('Files'), [agentFile('writer', 'Writer'), packFile('notes.md', 'No front matter.'), packFile('brief.schema.json', '{')])
    await user.click(within(dialog).getByRole('button', { name: 'Import' }))
    const problems = await within(dialog).findByRole('list', { name: 'Import problems' })
    expect(within(problems).getAllByRole('listitem').map((li) => li.textContent)).toEqual([
      "notes.md: An agent file starts with front matter between '---' lines (title, description, model, tools), then the prompt.",
      'brief.schema.json: The file is not valid JSON.',
    ])
    expect(within(dialog).getByText("The file couldn't be imported.")).toBeInTheDocument()
    expect(pack.agents).toEqual([])
  })

  it('FR462_import_confirm: replacing components asks first, listing them, then imports with confirm=true', async () => {
    const { project, pack } = userPackMemberOf('contributor', { agents: [fixtures.agent('writer', { title: 'Old writer' })] })
    const { user, dialog } = await openImport(project.id)
    await user.upload(within(dialog).getByLabelText('Files'), [agentFile('writer', 'New writer'), agentFile('editor', 'Editor')])
    await user.click(within(dialog).getByRole('button', { name: 'Import' }))
    const replaces = await within(dialog).findByRole('list', { name: 'Components to replace' })
    expect(within(replaces).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Agent writer'])
    expect(pack.agents.map((a) => a.title)).toEqual(['Old writer'])
    await user.click(within(dialog).getByRole('button', { name: 'Replace them' }))
    expect(await screen.findByText('Imported: 1 added, 1 replaced.')).toBeInTheDocument()
    expect(userPacksDb.imports.map((i) => [i.files, i.confirm])).toEqual([
      [['writer.md', 'editor.md'], false],
      [['writer.md', 'editor.md'], true],
    ])
    expect(pack.agents.map((a) => a.title)).toEqual(['Editor', 'New writer'])
    // The Overview's counts refresh.
    expect(await within(await packRegion()).findByRole('link', { name: '2 agents' })).toBeInTheDocument()
  })

  it('FR462_import_limit: LIMIT_EXCEEDED names the limit', async () => {
    const { project } = userPackMemberOf('contributor')
    server.use(http.post('*/api/engine-projects/:id/pack/import', () => problem(409, 'LIMIT_EXCEEDED', 'Too many.', { reason: 'agents' })))
    const { user, dialog } = await openImport(project.id)
    await user.upload(within(dialog).getByLabelText('Files'), [agentFile('writer', 'Writer')])
    await user.click(within(dialog).getByRole('button', { name: 'Import' }))
    expect(await within(dialog).findByText("You've reached the limit of 30 agents.")).toBeInTheDocument()
  })

  it('FR462_upload_on_page: Upload on a builder page imports one file of that kind', async () => {
    const { project, pack } = userPackMemberOf('owner')
    const { user } = await openEngine(`/engine/${project.id}/agents`)
    await user.click(await screen.findByRole('button', { name: 'Upload an agent' }))
    const dialog = await screen.findByRole('dialog', { name: 'Upload an agent' })
    expect(within(dialog).getByLabelText('Files')).toHaveAttribute('accept', '.md')
    await user.upload(within(dialog).getByLabelText('Files'), [agentFile('writer', 'Writer')])
    await user.click(within(dialog).getByRole('button', { name: 'Import' }))
    expect(await screen.findByRole('link', { name: 'Writer' })).toHaveAttribute('href', `/engine/${project.id}/agents/writer`)
    expect(pack.agents.map((a) => a.key)).toEqual(['writer'])
  })

  it('FR462_a11y: the import dialog has no axe violations', async () => {
    const { project } = userPackMemberOf('contributor')
    const { dialog } = await openImport(project.id)
    expect(await axeViolations(dialog)).toEqual([])
  })
})
