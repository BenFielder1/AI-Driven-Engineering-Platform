import { cleanup, screen, waitFor, within } from '@testing-library/react'
import type userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { fixtures, nextVersion, reviewCanvas } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

type User = ReturnType<typeof userEvent.setup>

const components = () => ({
  agents: [fixtures.agent('writer'), fixtures.agent('editor')],
  artifacts: [fixtures.template('brief', { input: true }), fixtures.template('post_draft')],
})

async function openCanvas(projectId: string, key: string) {
  const utils = await openEngine(`/engine/${projectId}/pipelines/${key}`)
  await screen.findByRole('group', { name: /canvas editor$/ })
  return utils
}

/** The outline's nodes and edges as text (an empty list shows as []), without the live problem counts. */
function outline() {
  const panel = screen.getByRole('region', { name: 'Outline' })
  const rows = (name: string) => {
    const list = within(panel).queryByRole('list', { name })
    return list ? within(list).getAllByRole('listitem').map((li) => (within(li).getAllByRole('button')[0]?.textContent ?? '').replace(/, \d+ problems?$/, '')) : []
  }
  return { nodes: rows('Nodes'), edges: rows('Edges') }
}

/** The node ids the canvas draws. */
const canvasNodes = () =>
  within(screen.getByTestId('pipeline-canvas'))
    .queryAllByTestId(/^canvas-node-/)
    .map((n) => n.getAttribute('data-testid')?.replace('canvas-node-', ''))

/** The node ids the outline lists. */
const outlineNodes = () =>
  within(screen.getByRole('region', { name: 'Outline' }))
    .queryAllByRole('listitem')
    .flatMap((li) => li.getAttribute('data-node-id') ?? [])

async function press(user: User, button: HTMLElement, keys = '{Enter}') {
  button.focus()
  await user.keyboard(keys)
}

describe('FR-461: the canvas editor', () => {
  it('FR461_keyboard_only: add an Agent, connect it to a Gate and undo; the outline matches the canvas after each step', async () => {
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', { nodes: [], edges: [] })] })
    const { user } = await openCanvas(project.id, 'flow')
    const palette = screen.getByRole('navigation', { name: 'Palette' })
    expect(outline()).toEqual({ nodes: [], edges: [] })

    await press(user, within(palette).getByRole('button', { name: 'Add Agent node' }))
    await waitFor(() => {
      expect(canvasNodes()).toEqual(['agent_1'])
    })
    expect(outline()).toEqual({ nodes: ['Agent 1, Agent node, no agent chosen'], edges: [] })
    expect(outlineNodes()).toEqual(canvasNodes())

    await press(user, within(palette).getByRole('button', { name: 'Add Gate node' }))
    await waitFor(() => {
      expect(canvasNodes()).toEqual(['agent_1', 'gate_1'])
    })
    expect(outline().nodes).toEqual(['Agent 1, Agent node, no agent chosen', 'Gate 1, Gate node, approves nothing yet'])
    expect(outlineNodes()).toEqual(canvasNodes())

    // Select the agent from the outline, then "Connect to…" the gate in the inspector.
    await press(user, within(screen.getByRole('list', { name: 'Nodes' })).getByRole('button', { name: /^Agent 1,/ }))
    const inspector = screen.getByRole('region', { name: 'Agent node: Agent 1' })
    const target = within(inspector).getByRole('combobox', { name: 'Target node' })
    expect(target).toHaveDisplayValue('Gate 1 (gate_1)')
    const connect = within(inspector).getByRole('button', { name: 'Connect' })
    await press(user, connect)
    expect(outline()).toEqual({ nodes: ['Agent 1, Agent node, no agent chosen', 'Gate 1, Gate node, approves nothing yet'], edges: ['Agent 1 to Gate 1, success'] })
    expect(outlineNodes()).toEqual(canvasNodes())

    await press(user, connect, '{Control>}z{/Control}')
    expect(outline()).toEqual({ nodes: ['Agent 1, Agent node, no agent chosen', 'Gate 1, Gate node, approves nothing yet'], edges: [] })
    expect(outlineNodes()).toEqual(canvasNodes())
    expect(screen.getByText('Undone.')).toBeInTheDocument()
  })

  it('FR461_keyboard_move_delete: arrow keys on the canvas move the selected node; Delete removes it', async () => {
    const { project, pack } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow')] })
    const { user } = await openCanvas(project.id, 'flow')
    await press(user, within(screen.getByRole('list', { name: 'Nodes' })).getByRole('button', { name: /^Done,/ }))
    await press(user, screen.getByTestId('pipeline-canvas'), '{Shift>}{ArrowDown}{/Shift}')
    await press(user, screen.getByTestId('pipeline-canvas'), '{Delete}')
    expect(outline().nodes).toEqual(['Draft, Agent node, agent writer', 'Review, Gate node, approves post_draft'])
    expect(outline().edges).toEqual(['Draft to Review, success', 'Review to Draft, reject'])
    await waitFor(
      () => {
        expect(requestsTo('PUT', `/pack/pipelines/flow`)).toHaveLength(1)
      },
      { timeout: 3000 },
    )
    const body = requestsTo('PUT', `/pack/pipelines/flow`)[0]?.body as { canvas: { nodes: { id: string }[] } }
    expect(body.canvas.nodes.map((n) => n.id)).toEqual(['draft', 'review'])
    expect(pack.pipelines[0]?.canvas).toEqual(body.canvas)
  })

  it('FR461_diagnostics: a problem shows on its node, in the outline and in the list, which focuses the node', async () => {
    const doc = reviewCanvas()
    doc.edges = doc.edges.filter((e) => e.id !== 'e_review_done')
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', doc)] })
    const { user } = await openCanvas(project.id, 'flow')
    const problems = screen.getByRole('region', { name: 'Problems' })
    const item = await within(problems).findByRole('button', { name: /CANVAS_DEAD_END 'review' has no success edge/ })
    expect(within(problems).getAllByRole('listitem').length).toBeGreaterThanOrEqual(1)
    expect(within(screen.getByTestId('canvas-node-review')).getByText(/^\d+ problems?$/)).toBeInTheDocument()
    await user.click(item)
    const row = within(screen.getByRole('list', { name: 'Nodes' })).getByRole('button', { name: /^Review, Gate node, approves post_draft, \d+ problems?$/ })
    await waitFor(() => {
      expect(row).toHaveFocus()
    })
    expect(row).toHaveAttribute('aria-pressed', 'true')
    expect(screen.getByRole('region', { name: 'Gate node: Review' })).toBeInTheDocument()
  })

  it('FR461_autosave_conflict: a stale autosave offers Reload; the user’s document stays until then and is kept to copy', async () => {
    const pipeline = fixtures.canvasPipeline('flow')
    const { project, pack } = userPackMemberOf('contributor', { ...components(), pipelines: [pipeline] })
    const { user } = await openCanvas(project.id, 'flow')
    pack.pipelines = [{ ...pipeline, title: 'Changed elsewhere', version: nextVersion() }]
    await press(user, within(screen.getByRole('navigation', { name: 'Palette' })).getByRole('button', { name: 'Add End node' }))
    expect(await screen.findByText('Someone else changed this pipeline', {}, { timeout: 3000 })).toBeInTheDocument()
    expect(requestsTo('PUT', '/pack/pipelines/flow')[0]?.body).toMatchObject({ version: pipeline.version, mode: 'canvas' })
    expect(outline().nodes).toContain('End 1, End node, run completes')
    expect(screen.getByText('Not saved: someone else changed this pipeline')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Reload' }))
    await waitFor(() => {
      expect(outline().nodes).not.toContain('End 1, End node, run completes')
    })
    expect(screen.getByText('Your unsaved changes')).toBeInTheDocument()
    expect(screen.getByDisplayValue('Changed elsewhere')).toBeInTheDocument()
  })

  it('FR461_autosave_unmount: an edit made while a save runs is sent after it, with the version it returned, when the editor closes', async () => {
    const pipeline = fixtures.canvasPipeline('flow')
    const { project, pack } = userPackMemberOf('contributor', { ...components(), pipelines: [pipeline] })
    let release: () => void = () => undefined
    const held = new Promise<void>((resolve) => {
      release = resolve
    })
    // Hold the saves until released, then let the pack mock answer them.
    server.use(
      http.put('*/api/engine-projects/:id/pack/pipelines/:key', async () => {
        await held
        return undefined
      }),
    )
    const { user } = await openCanvas(project.id, 'flow')
    const palette = screen.getByRole('navigation', { name: 'Palette' })
    await press(user, within(palette).getByRole('button', { name: 'Add End node' }))
    expect(await screen.findAllByText('Saving…', {}, { timeout: 3000 })).not.toHaveLength(0)
    await press(user, within(palette).getByRole('button', { name: 'Add Gate node' }))
    cleanup()
    release()
    await waitFor(
      () => {
        expect(requestsTo('PUT', '/pack/pipelines/flow')).toHaveLength(2)
      },
      { timeout: 3000 },
    )
    const [first, second] = requestsTo('PUT', '/pack/pipelines/flow').map((r) => r.body as { version: number; canvas: { nodes: { id: string }[] } })
    expect(first?.version).toBe(pipeline.version)
    expect(second?.version).not.toBe(pipeline.version)
    expect(second?.canvas.nodes.map((n) => n.id)).toEqual(['draft', 'review', 'done', 'end_1', 'gate_1'])
    // The second save was accepted (its version was the one the first returned), so the pack holds its document.
    expect(pack.pipelines[0]?.canvas).toEqual(second?.canvas)
  })

  it('FR461_delete_focus: after a delete, focus moves to the next outline row (or the previous one)', async () => {
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow')] })
    const { user } = await openCanvas(project.id, 'flow')
    const nodes = screen.getByRole('list', { name: 'Nodes' })
    await press(user, within(nodes).getByRole('button', { name: 'Delete Review' }))
    await waitFor(() => {
      expect(within(nodes).getByRole('button', { name: /^Done,/ })).toHaveFocus()
    })
    await press(user, within(nodes).getByRole('button', { name: 'Delete Done' }))
    await waitFor(() => {
      expect(within(nodes).getByRole('button', { name: /^Draft,/ })).toHaveFocus()
    })
  })

  it('FR461_viewer_read_only: a Viewer sees the canvas, inspector and outline, with no palette or edits', async () => {
    const { project } = userPackMemberOf('viewer', { ...components(), pipelines: [fixtures.canvasPipeline('flow')] })
    const { user } = await openCanvas(project.id, 'flow')
    expect(screen.getByText(/You can view this pack but not change it/)).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Palette' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Undo' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^Delete/ })).not.toBeInTheDocument()
    expect(outline().nodes).toHaveLength(3)
    await press(user, within(screen.getByRole('list', { name: 'Nodes' })).getByRole('button', { name: /^Draft,/ }))
    const inspector = screen.getByRole('region', { name: 'Agent node: Draft' })
    expect(within(inspector).getByRole('combobox', { name: 'Agent' })).toBeDisabled()
    expect(within(inspector).queryByRole('button', { name: 'Connect' })).not.toBeInTheDocument()
    await press(user, screen.getByTestId('pipeline-canvas'), '{Delete}')
    expect(outline().nodes).toHaveLength(3)
    expect(requestsTo('PUT', '/pack/pipelines/flow')).toHaveLength(0)
  })

  it('FR461_a11y: the canvas editor has no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow')] })
    const { container } = await openCanvas(project.id, 'flow')
    await screen.findByTestId('canvas-node-draft')
    await within(screen.getByRole('region', { name: 'Problems' })).findByText('No problems: the pipeline compiles.')
    expect(await axeViolations(container)).toEqual([])
  })
})
