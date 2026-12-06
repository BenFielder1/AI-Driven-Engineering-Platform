import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { problem } from '../../../mocks/handlers/problem'
import { fixtures, nextVersion, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { currentHref } from '../../../test/render'
import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { packFile, userPackMemberOf } from '../pack-builder.test-utils'

const citations = () => fixtures.rule('citations', { title: 'Citations' })
const usingCitations = () => fixtures.pipeline('script', { yaml: 'pipeline: script\nstages:\n  - id: draft\n    validate: [{ rule: citations }]\n' })
const definitionField = () => screen.getByLabelText('Definition')

describe('FR-513: rules in a pack', ROUTE_TESTS, () => {
  it('FR513_list: lists the rules with type, problems and users; New and Upload; Rules is in the pack builder nav', async () => {
    const { project } = userPackMemberOf('contributor', { rules: [citations(), fixtures.rule('lengths', { title: 'Lengths' })], pipelines: [usingCitations()] })
    await openEngine(`/engine/${project.id}/rules`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Rules' })).toBeInTheDocument()
    const list = await screen.findByRole('list', { name: 'Rules' })
    expect(within(list).getByRole('link', { name: 'Citations' })).toHaveAttribute('href', `/engine/${project.id}/rules/citations`)
    const rows = within(list).getAllByRole('listitem')
    expect(rows[0]).toHaveTextContent('citations · Check · no problems · used by script')
    expect(rows[1]).toHaveTextContent('lengths · Check · no problems · not used yet')
    expect(screen.getByRole('link', { name: 'New rule' })).toHaveAttribute('href', `/engine/${project.id}/rules?new=1`)
    expect(screen.getByRole('button', { name: 'Upload a rule' })).toBeInTheDocument()
    const nav = screen.getByRole('navigation', { name: 'Engine project sections' })
    expect(within(nav).getByRole('link', { name: 'Rules' })).toHaveAttribute('href', `/engine/${project.id}/rules`)
    expect(document.title).toBe('Rules · Triage desk · Tevrin')
  })

  it('FR513_empty_and_viewer: an empty pack offers New rule; a Viewer gets a read-only editor and no tester', async () => {
    const { project } = userPackMemberOf('owner')
    await openEngine(`/engine/${project.id}/rules`)
    expect(await screen.findByText('No rules yet')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'New rule' })).toBeInTheDocument()

    cleanup()
    const viewer = userPackMemberOf('viewer', { rules: [citations()] })
    await openEngine(`/engine/${viewer.project.id}/rules/citations`)
    expect(await screen.findByLabelText('Definition')).toHaveAttribute('readonly')
    expect(screen.getByLabelText('Title')).toHaveAttribute('readonly')
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Add an example' })).not.toBeInTheDocument()
    expect(screen.getByText('Contributors and Owners can test a rule.')).toBeInTheDocument()
  })

  it('FR513_create: a new rule starts from one check, is created with its definition object and opens its editor', async () => {
    const { project, pack } = userPackMemberOf('contributor')
    const { user, router } = await openEngine(`/engine/${project.id}/rules?new=1`)
    expect(await screen.findByRole('heading', { level: 2, name: 'New rule' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Create rule' }))
    expect(await screen.findByRole('link', { name: 'Enter a key.' })).toHaveAttribute('href', '#rule-key')
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/rules`)).toHaveLength(0)
    await user.type(screen.getByLabelText('Key'), 'non-empty')
    await user.type(screen.getByLabelText('Title'), 'Non-empty')
    await user.click(screen.getByRole('button', { name: 'Create rule' }))
    await waitFor(() => {
      expect(currentHref(router)).toBe(`/engine/${project.id}/rules/non-empty`)
    })
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/rules`)[0]?.body).toEqual({
      key: 'non-empty',
      title: 'Non-empty',
      type: 'check',
      definition: { inputs: { doc: 'output' }, checks: [{ id: 'R1', kind: 'require', that: 'size(doc) > 0', message: 'the output is empty' }] },
      examples: [],
    })
    expect(pack.rules.map((r) => r.key)).toEqual(['non-empty'])
  })

  it('FR513_key_order: a stored definition is laid out as a rule file: inputs, checks; id, kind, when, parameters, message', async () => {
    const stored = { checks: [{ message: 'm', that: 'true', kind: 'require', id: 'R1' }], inputs: { b: 'output', a: { optional: true, artifact: 'notes' } } }
    const { project } = userPackMemberOf('contributor', { rules: [fixtures.rule('order', { definition: stored, examples: [] })] })
    await openEngine(`/engine/${project.id}/rules/order`)
    await waitFor(() => {
      expect(definitionField()).toHaveValue(
        JSON.stringify({ inputs: { a: { artifact: 'notes', optional: true }, b: 'output' }, checks: [{ id: 'R1', kind: 'require', that: 'true', message: 'm' }] }, null, 2),
      )
    })
  })

  it('FR513_diagnostics: a refused save lists each problem at its path and position, with the formula marked; Show puts the caret there', async () => {
    const { project } = userPackMemberOf('contributor', { rules: [citations()] })
    const { user } = await openEngine(`/engine/${project.id}/rules/citations`)
    await waitFor(() => {
      expect((definitionField() as HTMLTextAreaElement).value).toContain('size(l.factIds) > 0')
    })
    const text = (definitionField() as HTMLTextAreaElement).value.replace('size(l.factIds) > 0', 'size(l.factIds > 0').replace('notes.facts.map(f, f.id)', 'nope(f)')
    await user.clear(definitionField())
    definitionField().focus()
    await user.paste(text)
    await user.click(screen.getByRole('button', { name: 'Save' }))
    const problems = await screen.findByRole('list', { name: 'Rule problems' })
    const items = within(problems).getAllByRole('listitem')
    expect(items[0]).toHaveTextContent('checks[0].that, character 5: This bracket is never closed.')
    expect(items[0]).toHaveTextContent("This formula can't be read.")
    expect(items[0]?.querySelector('mark')?.textContent).toBe('(')
    expect(items[1]).toHaveTextContent("checks[1].in, character 1: 'nope' isn't a function in the catalogue.")
    expect(items[1]).toHaveTextContent("This formula uses a name that isn't one of the rule's inputs")
    expect(screen.getByText('The rule wasn’t saved (2 problems)')).toBeInTheDocument()
    // The summary links to the definition, which lists each line under it.
    expect(screen.getByRole('link', { name: /checks\[0\]\.that: This bracket is never closed\. \(character 5\)/ })).toHaveAttribute('href', '#rule-definition')

    await user.click(within(items[0] ?? problems).getByRole('button', { name: /Show in the definition/ }))
    const field = definitionField() as HTMLTextAreaElement
    expect(field).toHaveFocus()
    expect(field.value.slice(field.selectionStart, field.selectionStart + 9)).toBe('(l.factId')
  })

  it('FR513_conflict: a stale save offers Reload, keeping the definition as typed and every example below the form', async () => {
    const { project, pack } = userPackMemberOf('contributor', { rules: [citations()] })
    const { user } = await openEngine(`/engine/${project.id}/rules/citations`)
    await screen.findByLabelText('Title')
    // The definition as typed and a changed example must both survive the reload.
    const field = definitionField() as HTMLTextAreaElement
    const typed = field.value.replace('size(l.factIds) > 0', 'size(l.factIds) >= 1')
    await user.clear(field)
    field.focus()
    await user.paste(typed)
    screen.getByLabelText('Expected findings of grounded').focus()
    await user.paste('S9: a finding')
    pack.rules = [{ ...citations(), title: 'Renamed', version: nextVersion() }]
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Someone else changed this rule')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Reload' }))
    await waitFor(() => {
      expect(screen.getByLabelText('Title')).toHaveValue('Renamed')
    })
    await user.click(screen.getByText('Your unsaved changes'))
    const kept = screen.getByText(/^Title: Citations/)
    expect(kept.textContent).toContain(`Definition:
${typed}

Examples:`)
    expect(kept.textContent).toContain('size(l.factIds) >= 1')
    expect(kept.textContent).toContain('"name": "grounded"')
    expect(kept.textContent).toContain('"S9: a finding"')
    expect(kept.textContent).toContain('\\"script\\"')
  })

  it('FR513_limits: LIMIT_EXCEEDED names the rules limit, and for examples both their count and their size', async () => {
    const { project } = userPackMemberOf('contributor', { rules: [citations()] })
    server.use(http.post('*/api/engine-projects/:id/pack/rules', () => problem(409, 'LIMIT_EXCEEDED', 'Too many.', { reason: 'rules' })))
    const created = await openEngine(`/engine/${project.id}/rules?new=1`)
    await created.user.type(await screen.findByLabelText('Key'), 'more')
    await created.user.type(screen.getByLabelText('Title'), 'More')
    await created.user.click(screen.getByRole('button', { name: 'Create rule' }))
    expect(await screen.findByText("You've reached the limit of 60 rules.")).toBeInTheDocument()

    cleanup()
    const edited = await openEngine(`/engine/${project.id}/rules/citations`)
    await screen.findByLabelText('Title')
    server.use(http.put('*/api/engine-projects/:id/pack/rules/:key', () => problem(409, 'LIMIT_EXCEEDED', 'Too big.', { reason: 'rule_examples' })))
    await edited.user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText("You've reached the limit of 20 examples per rule, and 256 KB of examples in all.")).toBeInTheDocument()
  })

  it('FR513_used_by_and_delete: a rule a pipeline names cannot be deleted; an unused one can', async () => {
    const { project, pack } = userPackMemberOf('owner', { rules: [citations(), fixtures.rule('spare', { title: 'Spare' })], pipelines: [usingCitations()] })
    const { user } = await openEngine(`/engine/${project.id}/rules/citations`)
    const usedBy = await screen.findByRole('list', { name: 'Used by' })
    expect(await within(usedBy).findByRole('link', { name: 'Script' })).toHaveAttribute('href', `/engine/${project.id}/pipelines/script`)
    await user.click(screen.getByRole('button', { name: 'Delete' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    expect(await screen.findByText('citations is used by script. Remove it there first.')).toBeInTheDocument()

    cleanup()
    const second = await openEngine(`/engine/${project.id}/rules/spare`)
    await second.user.click(await screen.findByRole('button', { name: 'Delete' }))
    await second.user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    await waitFor(() => {
      expect(currentHref(second.router)).toBe(`/engine/${project.id}/rules`)
    })
    expect(pack.rules.map((r) => r.key)).toEqual(['citations'])
  })

  it('FR513_upload: a .rule.yaml file is imported from the Rules page', async () => {
    const { project, pack } = userPackMemberOf('contributor')
    const { user } = await openEngine(`/engine/${project.id}/rules`)
    await user.click(await screen.findByRole('button', { name: 'Upload a rule' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByLabelText('Files')).toHaveAttribute('accept', '.yaml')
    await user.upload(within(dialog).getByLabelText('Files'), [packFile('citations.rule.yaml', 'key: "citations"\ntype: check\ntitle: "Citations"\n')])
    await user.click(within(dialog).getByRole('button', { name: 'Import' }))
    await waitFor(() => {
      expect(pack.rules.map((r) => [r.key, r.title])).toEqual([['citations', 'Citations']])
    })
  })

  it('FR513_readiness: the Overview counts the rules, and a rule with a failing example is a Fix item linked to the rule', async () => {
    userPacksDb.ruleRuns.citations = () => ({ findings: ['S1: lines[0] is a claim with no fact'] })
    const { project } = userPackMemberOf('contributor', { rules: [citations()] })
    await openEngine(`/engine/${project.id}`)
    const region = await screen.findByRole('region', { name: 'Pack' })
    expect(await within(region).findByRole('link', { name: '1 rules' })).toHaveAttribute('href', `/engine/${project.id}/rules`)
    const list = within(region).getByRole('list', { name: 'Readiness checklist' })
    expect(within(list).getByRole('link', { name: 'Rule Citations: 1 problem' })).toHaveAttribute('href', `/engine/${project.id}/rules/citations`)
    expect(within(list).getByRole('link', { name: "Rule citations isn't used by any pipeline" })).toHaveAttribute('href', `/engine/${project.id}/rules/citations`)
    expect(within(within(region).getByRole('list', { name: 'Pack status' })).getByText("Can't run yet")).toBeInTheDocument()
  })

  it('FR513_canvas_inspector: an agent node offers the pack’s check rules for validation, requirements and veto, each linked to its rule', async () => {
    const { project } = userPackMemberOf('contributor', {
      agents: [fixtures.agent('writer'), fixtures.agent('editor')],
      artifacts: [fixtures.template('brief', { input: true }), fixtures.template('post_draft')],
      rules: [citations()],
      pipelines: [fixtures.canvasPipeline('flow')],
    })
    const { user } = await openEngine(`/engine/${project.id}/pipelines/flow`)
    await screen.findByRole('group', { name: /canvas editor$/ })
    within(screen.getByRole('list', { name: 'Nodes' })).getByRole('button', { name: /^Draft,/ }).focus()
    await user.keyboard('{Enter}')
    const inspector = screen.getByRole('region', { name: 'Agent node: Draft' })
    for (const legend of ['Validation rules', 'Requirement rules', 'Veto rules']) {
      const group = await within(inspector).findByRole('group', { name: legend })
      expect(within(group).getByRole('checkbox', { name: /Citations/ })).not.toBeChecked()
      expect(within(group).getByRole('link', { name: 'Open rule Citations' })).toHaveAttribute('href', `/engine/${project.id}/rules/citations`)
    }
  })

  it('FR513_a11y: the list and the editor have no axe violations', async () => {
    const { project } = userPackMemberOf('owner', { rules: [citations()] })
    const list = await openEngine(`/engine/${project.id}/rules`)
    await screen.findByRole('list', { name: 'Rules' })
    expect(await axeViolations(list.container)).toEqual([])
    cleanup()
    const editor = await openEngine(`/engine/${project.id}/rules/citations`)
    await screen.findByLabelText('Definition')
    expect(await axeViolations(editor.container)).toEqual([])
  })
})
