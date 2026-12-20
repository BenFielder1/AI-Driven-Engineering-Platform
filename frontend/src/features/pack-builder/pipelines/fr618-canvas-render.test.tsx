import { screen, waitFor, within } from '@testing-library/react'
import type userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

type User = ReturnType<typeof userEvent.setup>

/** FR-618: a template rule writing the brief as Markdown, and a computation (which a Render node doesn't offer). */
const components = () => ({
  agents: [fixtures.agent('writer')],
  artifacts: [fixtures.template('notes', { input: true }), fixtures.template('brief_md', { title: 'Brief', format: 'markdown', schema: null }), fixtures.template('fit')],
  rules: [
    fixtures.rule('brief-doc', { type: 'render', title: 'Brief doc', definition: { inputs: { notes: { artifact: 'notes' } }, format: 'markdown', template: '# {{ notes.title }}' }, examples: [] }),
    fixtures.rule('fit-score', { type: 'compute', title: 'Fit score', definition: { inputs: {}, output: { format: 'indented', value: { score: '1' } } }, examples: [] }),
  ],
})

async function openCanvas(projectId: string) {
  const utils = await openEngine(`/engine/${projectId}/pipelines/flow`)
  await screen.findByLabelText(/canvas editor$/)
  return utils
}

async function press(user: User, element: HTMLElement, keys = '{Enter}') {
  element.focus()
  await user.keyboard(keys)
}

const nodesList = () => screen.getByLabelText('Nodes', { selector: 'ul' })
const nodeRows = () => [...nodesList().querySelectorAll<HTMLElement>('[data-outline-node]')].map((b) => b.textContent.replace(/, \d+ problems?$/, ''))
const palette = () => screen.getByLabelText('Palette', { selector: 'nav' })
const inspector = (heading: string) => {
  const section = screen.getByText(heading, { selector: 'h3' }).closest<HTMLElement>('section')
  if (!section) throw new Error(`No inspector ${heading}`)
  return section
}
const optionsOf = (select: HTMLElement) => [...select.querySelectorAll('option')].map((o) => o.textContent)

describe('FR-618: the Render node on the canvas', ROUTE_TESTS, () => {
  it('FR618_render_node_palette: a Render node is added by keyboard, picks only render rules and writes only Markdown or text artefacts', async () => {
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', { nodes: [], edges: [] })] })
    const { user } = await openCanvas(project.id)

    await press(user, within(palette()).getByLabelText('Add Render node'))
    expect(nodeRows()).toEqual(['Render 1, Render node, no template rule chosen'])
    const node = inspector('Render node: Render 1')
    const rule = within(node).getByLabelText('Template rule', { selector: 'select' })
    expect(optionsOf(rule)).toEqual(['None', 'Brief doc (brief-doc)'])
    expect(rule).toHaveAccessibleDescription(/The pack's render rule this node runs/)
    expect(await within(node).findByText("Choose the template ('render' rule) this node runs.")).toBeInTheDocument()
    const output = within(node).getByLabelText('Output artefact', { selector: 'select' })
    expect(optionsOf(output)).toEqual(['None', 'Brief (brief_md)'])
    await user.selectOptions(rule, 'brief-doc')
    await user.selectOptions(output, 'brief_md')
    expect(within(node).getByText('Open rule Brief doc')).toHaveAttribute('href', `/engine/${project.id}/rules/brief-doc`)

    await press(user, within(palette()).getByLabelText('Add Render node Brief doc'))
    expect(nodeRows()).toEqual(['Render 1, Render node, template rule brief-doc', 'Render 2, Render node, template rule brief-doc'])
    await waitFor(
      () => {
        expect(requestsTo('PUT', '/pack/pipelines/flow').length).toBeGreaterThanOrEqual(1)
      },
      { timeout: 3000 },
    )
    const saved = (requestsTo('PUT', '/pack/pipelines/flow').at(-1)?.body as { canvas: { nodes: { id: string; type: string; data: Record<string, unknown> }[] } }).canvas.nodes
    expect(saved.map((n) => [n.id, n.type, n.data.rule ?? null, n.data.output ?? null])).toEqual([
      ['render_1', 'render', 'brief-doc', 'brief_md'],
      ['render_2', 'render', 'brief-doc', null],
    ])
  })

  it('FR618_json_output: a Render node writing a JSON artefact shows the problem on the node and under its output', async () => {
    const doc = {
      nodes: [
        { id: 'brief', type: 'render', position: { x: 0, y: 0 }, data: { rule: 'brief-doc', output: 'fit' } },
        { id: 'done', type: 'end', position: { x: 280, y: 0 }, data: { status: 'completed' } },
      ],
      edges: [{ id: 'e_brief_done', source: 'brief', target: 'done', kind: 'success' }],
    }
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', doc)] })
    const { user } = await openCanvas(project.id)
    expect(nodeRows()[0]).toBe('Brief, Render node, template rule brief-doc')
    expect(await screen.findByText(/Rule 'brief-doc' writes a Markdown or text document, but stage 'brief' outputs 'fit', a JSON artifact\./)).toBeInTheDocument()
    await press(user, [...nodesList().querySelectorAll<HTMLElement>('[data-outline-node]')][0] ?? nodesList())
    const node = inspector('Render node: Brief')
    const output = within(node).getByLabelText('Output artefact', { selector: 'select' })
    expect(output).toHaveDisplayValue('fit (a JSON artefact: choose a Markdown or text one)')
    expect(output).toHaveAccessibleDescription(/a JSON artifact/)
    expect(await axeViolations(node)).toEqual([])
  })
})
