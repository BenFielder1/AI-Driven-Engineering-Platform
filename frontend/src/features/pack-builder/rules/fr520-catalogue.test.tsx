import { screen, waitFor, within } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import { mockRuleCatalogue } from '../../../mocks/handlers/user-pack-rule-model'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { completionContext, diagnosticOfField, locatePath, offsetInString, orderDefinition, suggestionsFor, withCheck } from './rule-model'

const empty = { inputs: { doc: 'output' }, checks: [] }

async function openEditor(definition: unknown = empty) {
  const { project } = userPackMemberOf('contributor', { rules: [fixtures.rule('lengths', { title: 'Lengths', definition, examples: [] })] })
  const utils = await openEngine(`/engine/${project.id}/rules/lengths`)
  const field = await screen.findByLabelText<HTMLTextAreaElement>('Definition')
  return { ...utils, field }
}

/** Puts the caret at the end of `marker` in the definition and types `text` there. */
async function typeAfter(user: Awaited<ReturnType<typeof openEditor>>['user'], field: HTMLTextAreaElement, marker: string, text: string) {
  const at = field.value.indexOf(marker) + marker.length
  field.focus()
  field.setSelectionRange(at, at)
  await user.keyboard(text)
}

const help = () => screen.getByRole('region', { name: 'Help' })

describe('FR-520: catalogue completion and help in the Rules editor', ROUTE_TESTS, () => {
  it('FR520_function_completion: typing in a formula suggests the inputs and functions; Enter inserts the function', async () => {
    const { user, field } = await openEditor({ inputs: { doc: 'output' }, checks: [{ id: 'R1', kind: 'require', that: 'x', message: 'm' }] })
    await typeAfter(user, field, '"that": "x', ' && si')
    const list = screen.getByRole('listbox', { name: 'Suggestions' })
    expect(within(list).getAllByRole('option').map((o) => o.textContent)).toEqual(['sizefunction'])
    expect(field).toHaveAttribute('aria-activedescendant', within(list).getByRole('option').id)
    expect(screen.getByText('1 suggestion. Up and down to move, Enter to choose.')).toBeInTheDocument()
    // The help follows the highlighted suggestion.
    expect(help()).toHaveTextContent('size(value) returns number.')
    expect(help()).toHaveTextContent('Example: size([1, 2, 3]) gives 3')
    await user.keyboard('{Enter}')
    expect(field.value).toContain('"that": "x && size("')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
    await user.keyboard('doc)')
    expect(field.value).toContain('"that": "x && size(doc)"')
  })

  it('FR520_kind_and_macro_completion: a check kind in "kind", a list macro after a dot; Escape closes, Ctrl+Space asks', async () => {
    const { user, field } = await openEditor({ inputs: { doc: 'output' }, checks: [{ id: 'R1', kind: 'r', that: 'doc.f', message: 'm' }] })
    await typeAfter(user, field, '"kind": "r', 'e')
    const list = screen.getByRole('listbox', { name: 'Suggestions' })
    expect(within(list).getAllByRole('option').map((o) => o.textContent)).toEqual(['requirecheck kind', 'referencescheck kind'])
    await user.keyboard('{ArrowDown}')
    expect(help()).toHaveTextContent('Finds something when an id isn\'t in the valid list')
    await user.keyboard('{Escape}')
    expect(screen.queryByRole('listbox')).not.toBeInTheDocument()

    await typeAfter(user, field, '"that": "doc.f', 'i')
    expect(within(screen.getByRole('listbox', { name: 'Suggestions' })).getAllByRole('option').map((o) => o.textContent)).toEqual(['filtermacro'])
    await user.keyboard('{Tab}')
    expect(field.value).toContain('"that": "doc.filter("')

    // Ctrl+Space lists names with nothing typed.
    await typeAfter(user, field, '"that": "doc.filter(', '{Control>} {/Control}')
    expect(within(screen.getByRole('listbox', { name: 'Suggestions' })).getAllByRole('option')[0]).toHaveTextContent('docinput')
  })

  it('FR520_catalogue_browser: choosing a check kind shows its parameters and example; Add a check appends one with its required parameters', async () => {
    const { user, field } = await openEditor()
    await user.click(screen.getByText('Catalogue: check kinds and functions'))
    await user.click(within(screen.getByRole('list', { name: 'Check kinds' })).getByRole('button', { name: 'length, check kind' }))
    expect(help()).toHaveTextContent('Finds something when the length is outside the range.')
    const params = within(help()).getByRole('table', { name: 'Parameters of length' })
    expect(within(params).getByText('characters, words or items')).toBeInTheDocument()
    expect(help()).toHaveTextContent('finds L1: the title is 72 characters')
    await user.click(within(help()).getByRole('button', { name: 'Add a length check' }))
    await waitFor(() => {
      expect(JSON.parse(field.value)).toEqual({ inputs: { doc: 'output' }, checks: [{ id: 'C1', kind: 'length', value: '', unit: 'characters', message: '' }] })
    })
    await user.type(screen.getByLabelText('Filter the catalogue'), 'rou')
    expect(within(screen.getByRole('list', { name: 'Numbers functions' })).getAllByRole('button').map((b) => b.textContent)).toEqual(['round'])
  })

  it('FR520_catalogue_error: without the catalogue the editor still works, says why and offers Retry', async () => {
    let fail = true
    server.use(http.get('*/api/rules/catalogue', () => (fail ? new HttpResponse(null, { status: 500 }) : HttpResponse.json(mockRuleCatalogue))))
    const { user, field } = await openEditor()
    expect(await screen.findByText("Completion and help aren't available: the catalogue didn't load.")).toBeInTheDocument()
    expect(field).not.toHaveAttribute('readonly')
    fail = false
    await user.click(within(help()).getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText('Catalogue: check kinds and functions')).toBeInTheDocument()
  })

  it('FR520_a11y: the editor with suggestions open has no axe violations', async () => {
    const { user, field, container } = await openEditor({ inputs: { doc: 'output' }, checks: [{ id: 'R1', kind: 'require', that: 'x', message: 'm' }] })
    await typeAfter(user, field, '"that": "x', ' && s')
    await screen.findByRole('listbox', { name: 'Suggestions' })
    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-513, FR-520: the rule model', () => {
  const text = JSON.stringify({ inputs: { a: 'output' }, checks: [{ id: 'R1', that: 'say("hi") && size(a)' }] }, null, 2)

  it('FR513_locate: a diagnostic path and position map to the text, counting an escape as one character', () => {
    const span = locatePath(text, 'checks[0].that')
    expect(span && text.slice(span.start, span.end)).toBe('"say(\\"hi\\") && size(a)"')
    expect(span && text.charAt(offsetInString(text, span, 13))).toBe('s')
    expect(locatePath(text, '$')).toEqual({ start: 0, end: text.length })
    expect(locatePath(text, 'checks[3].that')).toBeNull()
    expect(locatePath('{ "a": ', 'a')).toBeNull()
  })

  it('FR513_field_errors: a refused save field reads as a diagnostic', () => {
    expect(diagnosticOfField('definition.checks[0].that', 'FORMULA_SYNTAX (at 4): Unexpected end.')).toEqual({ code: 'FORMULA_SYNTAX', path: 'checks[0].that', position: 4, message: 'Unexpected end.' })
    expect(diagnosticOfField('definition', 'The definition is a JSON object.')).toEqual({ code: '', path: '$', position: null, message: 'The definition is a JSON object.' })
    expect(diagnosticOfField('title', 'A title is required.')).toBeNull()
  })

  it('FR520_context: what the caret is in decides the suggestions', () => {
    const at = (t: string) => completionContext(t, t.length)
    expect(at('{ "checks": [{ "kind": "re')).toMatchObject({ kind: 'checkKind', prefix: 're' })
    expect(at('{ "checks": [{ "id": "R1", "ov')).toMatchObject({ kind: 'key', prefix: 'ov' })
    expect(at('{ "that": "notes.facts.ma')).toMatchObject({ kind: 'macro', prefix: 'ma' })
    expect(at('{ "that": "1.5')).toMatchObject({ kind: 'name', prefix: '' })
    expect(at('{ "that": "x + ro')).toMatchObject({ kind: 'name', prefix: 'ro' })
    expect(at('{ "that": 1')).toBeNull()
    const key = at('{ "checks": [{ "id": "R1", "ov')
    expect(key && suggestionsFor(key, mockRuleCatalogue, [], false).map((s) => s.name)).toEqual(['over'])
  })

  it('FR513_order: a stored definition is laid out as the rule file is', () => {
    const ordered = orderDefinition({ z: 1, checks: [{ message: 'm', where: 'w', as: 'l', over: 'o', that: 't', kind: 'each', id: 'S1', note: 'n' }], inputs: { b: 1, a: 2 } }, mockRuleCatalogue)
    expect(JSON.stringify(ordered)).toBe('{"inputs":{"a":2,"b":1},"checks":[{"id":"S1","kind":"each","over":"o","as":"l","where":"w","that":"t","message":"m","note":"n"}],"z":1}')
    expect(withCheck('not json', mockRuleCatalogue.checkKinds[0] ?? ({} as never))).toBeNull()
  })
})
