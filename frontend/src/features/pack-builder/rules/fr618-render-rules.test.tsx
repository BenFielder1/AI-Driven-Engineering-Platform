import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { errorMessages } from '../../../lib/errors'
import { fixtures, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { currentHref } from '../../../test/render'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { joinRender, renderFailure, renderParts, starterRender, templateCompletionContext, templateNames } from './render-model'

const template = '# {{ notes.title }}\n\n{{#each notes.points as p}}\n- {{ p }}\n{{/each}}\n'
const briefDoc = (overrides: { template?: string; inputs?: unknown } = {}) =>
  fixtures.rule('brief-doc', {
    type: 'render',
    title: 'Brief doc',
    definition: { format: 'markdown', template: overrides.template ?? template, inputs: { notes: { artifact: 'notes' } } },
    examples: [{ name: 'two points', inputs: overrides.inputs ?? { notes: { title: 'Plan', points: ['a', 'b'] } }, findings: [] }],
  })

const preview = () => screen.getByRole('region', { name: 'Preview result' })
const templateField = () => screen.getByLabelText<HTMLTextAreaElement>('Template')
const previews = (projectId: string, key = 'brief-doc') => requestsTo('POST', `/api/engine-projects/${projectId}/pack/rules/${key}/test`)

async function openRule(role: 'contributor' | 'viewer' = 'contributor', rule = briefDoc()) {
  const { project } = userPackMemberOf(role, { rules: [rule] })
  const utils = await openEngine(`/engine/${project.id}/rules/brief-doc`)
  await screen.findByLabelText('Template')
  return { ...utils, project }
}

describe('FR-618: template rules on the Rules page', ROUTE_TESTS, () => {
  it('FR618_model: a definition splits into format, template and the rest, and joins back; failures and names are read', () => {
    const parts = renderParts({ template: 'Hi {{ name }}', let: { n: '1' }, format: 'text', inputs: { name: 'output' } })
    expect(parts).toEqual({ format: 'text', template: 'Hi {{ name }}', rest: JSON.stringify({ inputs: { name: 'output' }, let: { n: '1' } }, null, 2) })
    expect(joinRender(parts)).toEqual({ value: { inputs: { name: 'output' }, let: { n: '1' }, format: 'text', template: 'Hi {{ name }}' } })
    expect(joinRender({ ...parts, rest: '{ "inputs": ' })).toHaveProperty('problem')
    expect(templateNames({ ...parts, template: '{{#each xs as x}}{{ x }}{{/each}}' })).toEqual(['name', 'n', 'x', 'x_index'])
    expect(renderFailure(['brief-doc: RENDER_FAILED: a map can’t be inserted'])).toBe('a map can’t be inserted')
    expect(renderFailure(['C1: something else'])).toBeNull()
    // Completion only inside an open tag, not after `as` or on a block keyword.
    expect(templateCompletionContext('Hi {{ na', 8)).toEqual({ kind: 'name', prefix: 'na', start: 6 })
    expect(templateCompletionContext('Hi {{ xs.fi', 11)).toEqual({ kind: 'macro', prefix: 'fi', start: 9 })
    expect(templateCompletionContext('Hi {{ name }} na', 16)).toBeNull()
    expect(templateCompletionContext('{{#each xs as it', 16)).toBeNull()
    expect(templateCompletionContext('{{#ea', 5)).toBeNull()
  })

  it('FR618_create: a new Template rule starts from a starter, previews once it has a key, and is created as type render', async () => {
    const { project, pack } = userPackMemberOf('contributor')
    const { user, router } = await openEngine(`/engine/${project.id}/rules?new=1`)
    await screen.findByRole('heading', { level: 2, name: 'New rule' })
    await user.selectOptions(screen.getByLabelText('Type'), 'render')
    expect(screen.getByLabelText('Format')).toHaveDisplayValue('Markdown')
    expect(templateField()).toHaveValue(starterRender.template)
    expect(screen.queryByLabelText('Definition')).not.toBeInTheDocument()
    expect(screen.getByLabelText('Inputs and let')).toHaveValue(JSON.stringify({ inputs: starterRender.inputs }, null, 2))
    expect(within(preview()).getByText(/Enter the rule’s key to see the preview\./)).toBeInTheDocument()
    expect(previews(project.id, 'brief-doc')).toHaveLength(0)

    await user.type(screen.getByLabelText('Key'), 'brief-doc')
    await user.type(screen.getByLabelText('Title'), 'Brief doc')
    const inputs = screen.getByLabelText('Preview inputs')
    await user.clear(inputs)
    inputs.focus()
    await user.paste('{ "notes": { "title": "Plan", "points": ["a", "b"] } }')
    expect(await within(preview()).findByRole('heading', { name: 'Plan' })).toBeInTheDocument()
    expect(within(preview()).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['a', 'b'])
    // The key, the definition and the inputs settle together: typing the key isn't a request per character.
    expect(previews(project.id).length).toBeGreaterThanOrEqual(1)
    expect(previews(project.id).length).toBeLessThanOrEqual(2)
    expect(previews(project.id).at(-1)?.body).toMatchObject({ type: 'render', example: null, inputs: { notes: { title: 'Plan' } }, definition: { format: 'markdown' } })

    await user.click(screen.getByRole('button', { name: 'Create rule' }))
    await waitFor(() => {
      expect(currentHref(router)).toBe(`/engine/${project.id}/rules/brief-doc`)
    })
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/rules`)[0]?.body).toEqual({
      key: 'brief-doc',
      title: 'Brief doc',
      type: 'render',
      definition: { inputs: starterRender.inputs, format: 'markdown', template: starterRender.template },
      examples: [],
    })
    expect(pack.rules[0]?.type).toBe('render')
  })

  it('FR618_live_preview: an example’s inputs build the document; text shows as written; typing sends one debounced request', async () => {
    const { user, project } = await openRule()
    expect(await within(preview()).findByRole('heading', { name: 'Plan' })).toBeInTheDocument()
    expect(screen.getByLabelText('Preview with')).toHaveDisplayValue('Example: two points')
    expect(previews(project.id)[0]?.body).toEqual({
      example: null,
      inputs: { notes: { title: 'Plan', points: ['a', 'b'] } },
      type: 'render',
      definition: { inputs: { notes: { artifact: 'notes' } }, format: 'markdown', template },
    })

    await user.selectOptions(screen.getByLabelText('Format'), 'text')
    await waitFor(() => {
      expect(within(preview()).getByLabelText('Rendered preview').tagName).toBe('PRE')
    })
    expect(within(preview()).getByLabelText('Rendered preview').textContent).toBe('# Plan\n\n- a\n- b\n')

    const before = previews(project.id).length
    const field = templateField()
    field.focus()
    field.setSelectionRange(field.value.length, field.value.length)
    await user.keyboard('Done.')
    await waitFor(() => {
      expect(within(preview()).getByLabelText('Rendered preview').textContent).toBe('# Plan\n\n- a\n- b\nDone.')
    })
    expect(previews(project.id).length - before).toBe(1)
    expect(screen.getByRole('status', { name: 'Preview outcome' })).toHaveTextContent('Preview updated.')
  })

  it('FR618_markdown_safe: inserted text is escaped and md() Markdown is shown without raw HTML', async () => {
    const rule = briefDoc({
      template: '# {{ notes.title }}\n\n{{ md(notes.body) }}\n',
      inputs: {
        notes: {
          title: '*x* <b>bold</b>',
          body: '**strong** <script>alert(1)</script> <img src=x onerror=alert(1)> [safe](https://acme.test/a) [mail](mailto:a@acme.test) [script](javascript:alert(1)) [relative](/api/engine-projects) ![pic](/api/pic.png)',
        },
      },
    })
    await openRule('contributor', rule)
    const heading = await within(preview()).findByRole('heading', { name: '*x* <b>bold</b>' })
    expect(heading.querySelector('b, em')).toBeNull()
    expect(within(preview()).getByText('strong').tagName).toBe('STRONG')
    expect(preview().querySelector('script, img, b')).toBeNull()
    // §4.129: links keep only https, http and mailto; others read as their text; no image loads, even same-origin.
    expect(within(preview()).getByRole('link', { name: 'safe' })).toHaveAttribute('href', 'https://acme.test/a')
    expect(within(preview()).getByRole('link', { name: 'mail' })).toHaveAttribute('href', 'mailto:a@acme.test')
    expect(within(preview()).queryByRole('link', { name: 'script' })).not.toBeInTheDocument()
    expect(within(preview()).queryByRole('link', { name: 'relative' })).not.toBeInTheDocument()
    expect(within(preview()).getByText('relative')).toBeInTheDocument()
    expect(within(preview()).getByText('[pic]')).toBeInTheDocument()
  })

  it('FR618_template_problems: an unclosed block is FORMULA_SYNTAX at its tag, shown with the template copy; Show puts the caret there', async () => {
    const { user, project } = await openRule()
    await within(preview()).findByRole('heading', { name: 'Plan' })
    const field = templateField()
    field.focus()
    field.setSelectionRange(0, 0)
    await user.keyboard('{{{{#if notes.title}}')
    const problems = await within(preview()).findByRole('list', { name: 'Rule problems' })
    expect(within(preview()).getByText('The preview can’t be built (1 problem)')).toBeInTheDocument()
    expect(problems).toHaveTextContent('template, character 1: The {{#if}} block is never closed.')
    expect(problems).toHaveTextContent("The template can't be read at the marked position.")
    expect(screen.getByRole('status', { name: 'Preview outcome' })).toHaveTextContent('The template has 1 problem.')

    // Move the caret away, then Show puts it back at the tag.
    field.setSelectionRange(10, 10)
    await user.click(within(problems).getByRole('button', { name: /Show in the template/ }))
    expect(field).toHaveFocus()
    expect(field.selectionStart).toBe(0)

    // The save is refused at the same place, under the Template field.
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('The rule wasn’t saved (1 problem)')).toBeInTheDocument()
    expect(field).toHaveAccessibleDescription(/template: The \{\{#if\}\} block is never closed\. \(character 1\)/)
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/rules/brief-doc`)).toHaveLength(1)
  })

  it('FR618_render_failed: a value that can’t be inserted shows RENDER_FAILED’s copy and the reason', async () => {
    const { user } = await openRule()
    await within(preview()).findByRole('heading', { name: 'Plan' })
    await user.selectOptions(screen.getByLabelText('Preview with'), 'sample')
    const inputs = screen.getByLabelText('Preview inputs')
    await user.clear(inputs)
    inputs.focus()
    await user.paste('{ "notes": { "title": { "a": 1 }, "points": [] } }')
    const alert = await within(preview()).findByText(errorMessages.RENDER_FAILED)
    expect(alert).toBeInTheDocument()
    expect(errorMessages.RENDER_FAILED).toBe('The document couldn\'t be built. Check the template and its inputs.')
    expect(within(preview()).getByText("'notes.title' is a map, which a template can't insert.")).toBeInTheDocument()
    expect(screen.getByRole('status', { name: 'Preview outcome' })).toHaveTextContent(errorMessages.RENDER_FAILED)

    await user.clear(inputs)
    inputs.focus()
    await user.paste('{ "notes": ')
    expect(await within(preview()).findByText(/The inputs aren’t valid JSON/)).toBeInTheDocument()
  })

  it('FR618_render_failed_position: a run-time error at a tag shows its line and character and Show puts the caret there', async () => {
    userPacksDb.ruleRuns['brief-doc'] = () => ({
      findings: ["brief-doc: RENDER_FAILED: template (at 2): a map can't be inserted"],
      output: null,
      error: { code: 'FORMULA_EVAL', message: "template (at 2): a map can't be inserted", position: 2 },
    })
    const { user } = await openRule()
    expect(await within(preview()).findByText(errorMessages.RENDER_FAILED)).toBeInTheDocument()
    expect(within(preview()).getByText('template, character 3')).toBeInTheDocument()
    const field = templateField()
    field.setSelectionRange(10, 10)
    await user.click(within(preview()).getByRole('button', { name: /Show in the template/ }))
    expect(field).toHaveFocus()
    expect(field.selectionStart).toBe(2)
  })

  it('FR618_excerpt_without_json: a template problem stays marked in the template while the inputs JSON doesn’t parse', async () => {
    const { user } = await openRule('contributor', briefDoc({ template: '{{#if notes.title}}x' }))
    // The rule's own problems come first (the preview lists them again).
    const ruleProblems = async () => (await screen.findAllByRole('list', { name: 'Rule problems' }))[0]
    const problems = await ruleProblems()
    expect(problems).toHaveTextContent('template, character 1: The {{#if}} block is never closed.')
    expect(problems?.querySelector('mark')).not.toBeNull()
    const rest = screen.getByLabelText('Inputs and let')
    rest.focus()
    await user.keyboard('{{')
    expect((await ruleProblems())?.querySelector('mark')).not.toBeNull()
    expect(await within(preview()).findByText(/Fix the definition first/)).toBeInTheDocument()
  })

  it('FR618_empty_template: an empty template is caught before saving', async () => {
    const { user, project } = await openRule()
    await user.clear(templateField())
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByRole('link', { name: /Write the template/ })).toHaveAttribute('href', '#rule-template')
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/rules/brief-doc`)).toHaveLength(0)
  })

  it('FR618_viewer: a Viewer sees the template read-only and no preview', async () => {
    const { project } = await openRule('viewer')
    expect(templateField()).toHaveAttribute('readonly')
    expect(screen.getByLabelText('Format')).toBeDisabled()
    expect(screen.getByText('Contributors and Owners can preview a template.')).toBeInTheDocument()
    expect(previews(project.id)).toHaveLength(0)
  })

  it('FR618_axe: the template rule editor with its preview has no violations', async () => {
    const { container } = await openRule()
    await within(preview()).findByRole('heading', { name: 'Plan' })
    expect(await axeViolations(container)).toEqual([])
  })
})
