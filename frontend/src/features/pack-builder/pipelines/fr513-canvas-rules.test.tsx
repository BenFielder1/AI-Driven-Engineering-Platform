import { cleanup, screen, waitFor, within } from '@testing-library/react'
import type userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

type User = ReturnType<typeof userEvent.setup>

/** FR-515: a computation reading two artefacts (as §4.120's fit-score). */
const fitScore = () =>
  fixtures.rule('fit-score', {
    type: 'compute',
    title: 'Fit score',
    definition: { inputs: { job: { artifact: 'job' }, fit: { artifact: 'post_draft' } }, output: { format: 'indented', value: { score: '1' } } },
    examples: [],
  })
/** FR-516: a data source reading the brief. */
const market = () =>
  fixtures.rule('market', {
    type: 'fetch',
    title: 'Market',
    definition: { inputs: { brief: { artifact: 'brief' } }, requests: [{ id: 'm', url: '"https://api.acme.test/m"' }] },
    examples: [],
  })

const components = () => ({
  agents: [fixtures.agent('writer'), fixtures.agent('editor')],
  artifacts: [fixtures.template('brief', { input: true }), fixtures.template('post_draft'), fixtures.template('job'), fixtures.template('fit')],
  rules: [fixtures.rule('citations', { title: 'Citations' }), fixtures.rule('lengths', { title: 'Lengths' }), fitScore(), market()],
})

async function openCanvas(projectId: string, key: string) {
  const utils = await openEngine(`/engine/${projectId}/pipelines/${key}`)
  await screen.findByLabelText(/canvas editor$/)
  return utils
}

async function press(user: User, element: HTMLElement, keys = '{Enter}') {
  element.focus()
  await user.keyboard(keys)
}

// Label and text queries: role queries over the whole editor are slow under jsdom.
const nodesList = () => screen.getByLabelText('Nodes', { selector: 'ul' })
const nodeRows = () =>
  [...nodesList().querySelectorAll<HTMLElement>('[data-outline-node]')].map((b) => b.textContent.replace(/, \d+ problems?$/, ''))

async function selectNode(user: User, name: RegExp) {
  const row = [...nodesList().querySelectorAll<HTMLElement>('[data-outline-node]')].find((b) => name.test(b.textContent))
  if (!row) {
    throw new Error(`No outline row ${String(name)}`)
  }
  await press(user, row)
}

function closest(element: HTMLElement, selector: string): HTMLElement {
  const found = element.closest<HTMLElement>(selector)
  if (!found) {
    throw new Error(`No ${selector} around the element`)
  }
  return found
}
/** The inspector, checking its heading names the node. */
const inspector = (heading: string) => closest(screen.getByText(heading, { selector: 'h3' }), 'section')
/** A fieldset by its legend. */
const fieldset = (container: HTMLElement, legend: string) => closest(within(container).getByText(legend, { selector: 'legend' }), 'fieldset')
const problemsRegion = () => closest(screen.getByText('Problems', { selector: 'h3' }), 'section')
const palette = () => screen.getByLabelText('Palette', { selector: 'nav' })

interface SavedNode {
  id: string
  type: string
  data: Record<string, unknown>
}
async function lastSave(count: number) {
  await waitFor(
    () => {
      expect(requestsTo('PUT', '/pack/pipelines/flow').length).toBeGreaterThanOrEqual(count)
    },
    { timeout: 3000 },
  )
  return (requestsTo('PUT', '/pack/pipelines/flow').at(-1)?.body as { canvas: { nodes: SavedNode[] } }).canvas.nodes
}

/** The canvas the API lays out for an imported YAML pipeline whose stages name rules (CanvasExpressibility.Layout). */
const importedCanvas = () => ({
  nodes: [
    {
      id: 'draft',
      type: 'agent',
      position: { x: 0, y: 0 },
      data: {
        agent: 'writer',
        inputs: ['brief'],
        output: 'post_draft',
        validators: [{ rule: 'citations', note: 'kept as written' }],
        veto: [{ rule: 'lengths' }],
        requires: [{ rule: 'citations' }],
        toolPolicy: 'read',
      },
    },
    { id: 'score', type: 'compute', position: { x: 280, y: 0 }, data: { title: 'Score', rule: 'fit-score', inputs: ['post_draft', 'brief'], output: 'fit' } },
    { id: 'done', type: 'end', position: { x: 560, y: 0 }, data: { status: 'completed' } },
  ],
  edges: [
    { id: 'e_draft_score', source: 'draft', target: 'score', kind: 'success' },
    { id: 'e_score_done', source: 'score', target: 'done', kind: 'success' },
  ],
})

describe('FR-513, FR-515, FR-516: rules on the canvas', ROUTE_TESTS, () => {
  it('FR513_pick_rules_keyboard: an agent node picks check rules for validation, requirements and veto by keyboard; they save as { rule } in order', async () => {
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow')] })
    const { user } = await openCanvas(project.id, 'flow')
    await selectNode(user, /^Draft,/)
    const agent = inspector('Agent node: Draft')
    // Only check rules are offered: a computation or a data source can't validate.
    expect(within(fieldset(agent, 'Validation rules')).queryByLabelText(/Fit score|Market/)).not.toBeInTheDocument()

    await press(user, within(fieldset(agent, 'Validation rules')).getByRole('checkbox', { name: /^Citations/ }), ' ')
    await press(user, within(fieldset(agent, 'Requirement rules')).getByRole('checkbox', { name: /^Lengths/ }), ' ')
    await press(user, within(fieldset(agent, 'Veto rules')).getByRole('checkbox', { name: /^Citations/ }), ' ')
    expect(within(fieldset(agent, 'Validation rules')).getByRole('checkbox', { name: /^Citations/ })).toBeChecked()
    expect(within(fieldset(agent, 'Validator agents')).getByRole('checkbox', { name: /^Editor/ })).toBeChecked()
    expect(within(fieldset(agent, 'Veto rules')).getByLabelText('Open rule Citations')).toHaveAttribute('href', `/engine/${project.id}/rules/citations`)
    expect(nodeRows()[0]).toBe('Draft, Agent node, agent writer, requires rule lengths, validated by rule citations, veto rule citations')
    expect(await screen.findByTestId('canvas-node-rules-draft')).toHaveTextContent('Rules: lengths, citations')

    const nodes = await lastSave(1)
    expect(nodes[0]?.data).toMatchObject({ validators: ['editor', { rule: 'citations' }], requires: [{ rule: 'lengths' }], veto: [{ rule: 'citations' }] })
  })

  it('FR515_FR516_palette_keyboard: Compute and Data source nodes are added from the palette by keyboard and pick a rule of their type', async () => {
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', { nodes: [], edges: [] })] })
    const { user } = await openCanvas(project.id, 'flow')

    await press(user, within(palette()).getByLabelText('Add Compute node'))
    expect(nodeRows()).toEqual(['Compute 1, Compute node, no compute rule chosen'])
    const compute = inspector('Compute node: Compute 1')
    const rule = within(compute).getByLabelText('Compute rule', { selector: 'select' })
    expect([...rule.querySelectorAll('option')].map((o) => o.textContent)).toEqual(['None', 'Fit score (fit-score)'])
    // The live check names the missing rule under the field.
    expect(await within(compute).findByText("Choose the computation ('compute' rule) this node runs.")).toBeInTheDocument()
    await user.selectOptions(rule, 'fit-score')
    await user.selectOptions(within(compute).getByLabelText('Output artefact', { selector: 'select' }), 'fit')
    expect(within(compute).getByText('Open rule Fit score')).toHaveAttribute('href', `/engine/${project.id}/rules/fit-score`)
    expect(fieldset(compute, 'Inputs')).toHaveAccessibleDescription(/read the artefacts the rule requires/)

    await press(user, within(palette()).getByLabelText('Add Data source node'))
    const fetch = inspector('Data source node: Fetch 1')
    expect([...within(fetch).getByLabelText('Data source rule', { selector: 'select' }).querySelectorAll('option')].map((o) => o.textContent)).toEqual(['None', 'Market (market)'])
    await press(user, within(palette()).getByLabelText('Add Data source node Market'))
    expect(nodeRows()).toEqual([
      'Compute 1, Compute node, compute rule fit-score',
      'Fetch 1, Data source node, no data source rule chosen',
      'Fetch 2, Data source node, data source rule market',
    ])

    const nodes = await lastSave(1)
    expect(nodes.map((n) => [n.id, n.type, n.data.rule ?? null])).toEqual([
      ['compute_1', 'compute', 'fit-score'],
      ['fetch_1', 'fetch', null],
      ['fetch_2', 'fetch', 'market'],
    ])
    expect(nodes[0]?.data).toMatchObject({ output: 'fit', inputs: [] })
  })

  it('FR513_FR515_diagnostics: rule problems show on their nodes and under their fields', async () => {
    const doc = {
      nodes: [
        { id: 'draft', type: 'agent', position: { x: 0, y: 0 }, data: { agent: 'writer', inputs: ['brief'], output: 'post_draft', validators: ['editor', { rule: 'ghost' }], requires: [{ rule: 'fit-score' }] } },
        { id: 'score', type: 'compute', position: { x: 280, y: 0 }, data: { rule: 'fit-score', output: 'fit' } },
        { id: 'done', type: 'end', position: { x: 560, y: 0 }, data: { status: 'completed' } },
      ],
      edges: [
        { id: 'e_draft_score', source: 'draft', target: 'score', kind: 'success' },
        { id: 'e_score_done', source: 'score', target: 'done', kind: 'success' },
      ],
    }
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', doc)] })
    const { user } = await openCanvas(project.id, 'flow')
    const problems = problemsRegion()
    expect(await within(problems).findByText("'ghost' isn't one of this pack's rules.", { exact: false })).toBeInTheDocument()
    expect(within(problems).getByText(/Rule 'fit-score' is a 'compute' rule/)).toBeInTheDocument()
    expect(within(problems).getByText(/No node before 'score' produces 'job'/)).toBeInTheDocument()
    expect(within(problems).getAllByText(/^(DEF_USER_PACK_REFERENCE|DEF_RULE_INPUT|CANVAS_INPUT)$/).map((c) => c.textContent)).toEqual(['DEF_USER_PACK_REFERENCE', 'DEF_RULE_INPUT', 'CANVAS_INPUT'])
    expect(within(await screen.findByTestId('canvas-node-draft')).getByText('2 problems')).toBeInTheDocument()
    expect(within(screen.getByTestId('canvas-node-score')).getByText('1 problem')).toBeInTheDocument()

    await selectNode(user, /^Draft,/)
    const agent = inspector('Agent node: Draft')
    const validation = fieldset(agent, 'Validation rules')
    expect(within(validation).getByLabelText('ghost (not a check rule of this pack)')).toBeChecked()
    expect(validation).toHaveAccessibleDescription(/'ghost' isn't one of this pack's rules\./)
    const requirements = fieldset(agent, 'Requirement rules')
    expect(within(requirements).getByLabelText('fit-score (not a check rule of this pack)')).toBeChecked()
    expect(requirements).toHaveAccessibleDescription(/Rule 'fit-score' is a 'compute' rule; a validator, veto or requirement names a 'check' rule\./)

    await selectNode(user, /^Score,/)
    const score = inspector('Compute node: Score')
    expect(within(score).getByLabelText('Compute rule', { selector: 'select' })).toHaveAccessibleDescription(/No node before 'score' produces 'job'/)
    // Clearing the wrong-type requirement by keyboard removes only that entry.
    await selectNode(user, /^Draft,/)
    await press(user, within(fieldset(inspector('Agent node: Draft'), 'Requirement rules')).getByRole('checkbox', { name: /^fit-score/ }), ' ')
    const nodes = await lastSave(1)
    expect(nodes[0]?.data).toMatchObject({ validators: ['editor', { rule: 'ghost' }], requires: [] })
  })

  it('FR513_rule_entries_round_trip: a canvas with { rule } entries and extra keys round-trips', async () => {
    const { project, pack } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', importedCanvas())] })
    const { user } = await openCanvas(project.id, 'flow')
    expect(nodeRows()).toEqual([
      'Draft, Agent node, agent writer, requires rule citations, validated by rule citations, veto rule lengths',
      'Score, Compute node, compute rule fit-score',
      'Done, End node, run completes',
    ])
    expect(await within(problemsRegion()).findByText('No problems: the pipeline compiles.')).toBeInTheDocument()
    await selectNode(user, /^Draft,/)
    const agent = inspector('Agent node: Draft')
    expect(within(fieldset(agent, 'Validation rules')).getByRole('checkbox', { name: /^Citations/ })).toBeChecked()
    expect(within(fieldset(agent, 'Veto rules')).getByRole('checkbox', { name: /^Lengths/ })).toBeChecked()
    await press(user, within(fieldset(agent, 'Validator agents')).getByRole('checkbox', { name: /^Editor/ }), ' ')

    const nodes = await lastSave(1)
    expect(nodes[0]?.data.validators).toEqual([{ rule: 'citations', note: 'kept as written' }, 'editor'])
    expect(nodes[0]?.data.requires).toEqual([{ rule: 'citations' }])
    expect(nodes[1]).toMatchObject({ type: 'compute', data: { rule: 'fit-score', inputs: ['post_draft', 'brief'], output: 'fit' } })

    // Reopened, the saved document reads back the same.
    expect(pack.pipelines[0]?.canvas).toMatchObject({ nodes })
    cleanup()
    const again = await openCanvas(project.id, 'flow')
    await selectNode(again.user, /^Draft,/)
    const reopened = inspector('Agent node: Draft')
    expect(within(fieldset(reopened, 'Validator agents')).getByRole('checkbox', { name: /^Editor/ })).toBeChecked()
    expect(within(fieldset(reopened, 'Validation rules')).getByRole('checkbox', { name: /^Citations/ })).toBeChecked()
  })

  it('FR513_usage: a rule a canvas pipeline names is used by it and cannot be deleted; the artefacts it reads count as used', async () => {
    const { project } = userPackMemberOf('owner', { ...components(), pipelines: [fixtures.canvasPipeline('flow', importedCanvas())] })
    await openEngine(`/engine/${project.id}/rules`)
    const rows = within(await screen.findByLabelText('Rules', { selector: 'ul' })).getAllByRole('listitem')
    expect(rows.map((r) => r.textContent.includes('used by flow'))).toEqual([true, true, true, false])
    cleanup()
    const editor = await openEngine(`/engine/${project.id}/rules/lengths`)
    await editor.user.click(await screen.findByRole('button', { name: 'Delete' }))
    await editor.user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    expect(await screen.findByText('lengths is used by flow. Remove it there first.')).toBeInTheDocument()
    cleanup()
    // `job` is read by fit-score (named by the Score node), so it isn't listed as unused; `market` is named nowhere.
    await openEngine(`/engine/${project.id}`)
    const list = await screen.findByLabelText('Readiness checklist', {}, { timeout: 5000 })
    expect(within(list).queryByText(/ job isn't used by any pipeline$/)).not.toBeInTheDocument()
    expect(within(list).getByText("Rule market isn't used by any pipeline")).toBeInTheDocument()
  })

  it('FR513_a11y: the inspector with rule pickers and a Compute node has no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { ...components(), pipelines: [fixtures.canvasPipeline('flow', importedCanvas())] })
    const { user, container } = await openCanvas(project.id, 'flow')
    await within(problemsRegion()).findByText('No problems: the pipeline compiles.')
    await selectNode(user, /^Draft,/)
    expect(await axeViolations(container)).toEqual([])
    await selectNode(user, /^Score,/)
    expect(await axeViolations(container)).toEqual([])
  })
})
