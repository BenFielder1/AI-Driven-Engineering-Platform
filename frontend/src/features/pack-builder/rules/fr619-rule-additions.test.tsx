import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { mockRuleCatalogue } from '../../../mocks/handlers/user-pack-rule-model'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { definitionKeysFor } from './definition-keys'
import { completionContext, suggestionsFor } from './rule-model'

const options = () => within(screen.getByRole('listbox', { name: 'Suggestions' })).getAllByRole('option').map((o) => o.textContent)

async function openEditor(definition: unknown, type: 'check' | 'render' = 'check') {
  const { project } = userPackMemberOf('contributor', { rules: [fixtures.rule('posting', { type, title: 'Posting', definition, examples: [] })] })
  const utils = await openEngine(`/engine/${project.id}/rules/posting`)
  const field = await screen.findByLabelText<HTMLTextAreaElement>(type === 'render' ? 'Inputs and let' : 'Definition')
  return { ...utils, field }
}

/** Puts the caret at the end of `marker` and types `text` there. */
async function typeAfter(user: Awaited<ReturnType<typeof openEditor>>['user'], field: HTMLTextAreaElement, marker: string, text: string) {
  const at = field.value.indexOf(marker) + marker.length
  field.focus()
  field.setSelectionRange(at, at)
  await user.keyboard(text)
}

describe('FR-619: the rule additions in the Rules editor', ROUTE_TESTS, () => {
  it('FR619_definition_keys: each rule type suggests its new fields (statuses, anchor, parse_error; base, fallback, fail_when; fetch inputs)', () => {
    const names = (type: Parameters<typeof definitionKeysFor>[0]) => definitionKeysFor(type).map(([n]) => n)
    for (const type of ['check', 'compute', 'fetch', 'render'] as const) {
      expect(names(type)).toEqual(expect.arrayContaining(['from_runs', 'statuses', 'anchor', 'parse_error']))
    }
    expect(names('fetch')).toEqual(expect.arrayContaining(['base', 'fallback', 'fail_when', 'when', 'error', 'not_found']))
    expect(names('compute')).toEqual(expect.arrayContaining(['fetch', 'fail_when', 'let']))
    expect(names('check')).not.toContain('fallback')
    const text = '{ "inputs": { "seen": { "from_runs": { "st'
    const ctx = completionContext(text, text.length)
    expect(ctx).toEqual({ kind: 'key', prefix: 'st', start: text.length - 2 })
    if (!ctx) return
    expect(suggestionsFor(ctx, mockRuleCatalogue, [], false, definitionKeysFor('check')).map((s) => s.name)).toEqual(['statuses'])
  })

  it('FR619_from_runs_keys: in a check rule, a from_runs key suggests statuses and anchor with their help; a source suggests parse_error', async () => {
    const { user, field } = await openEditor({ inputs: { seen: { from_runs: { pipeline: 'job-application', artifact: 'posting', window: '90d' } } }, checks: [] })
    await typeAfter(user, field, '"window": "90d"', ', "st')
    expect(options()).toEqual(['statuseskey'])
    const help = screen.getByRole('region', { name: 'Help' })
    expect(help).toHaveTextContent('from_runs: the run statuses to include, such as [completed, vetoed].')
    await user.keyboard('{Enter}')
    expect(field.value).toContain('"window": "90d", "statuses')

    await typeAfter(user, field, '"window": "90d", "statuses', '", "anc')
    expect(options()).toEqual(['anchorkey'])
    expect(help).toHaveTextContent('where the window ends: now (the default) or run_start')
  })

  it('FR619_catalogue: the new functions and as_written come from the catalogue: week_start, group_by, equals_ignore_case', async () => {
    const { user, field } = await openEditor({ inputs: { doc: 'output' }, checks: [{ id: 'R1', kind: 'require', that: 'x', message: 'm' }] })
    await typeAfter(user, field, '"that": "x', ' && week_')
    expect(options()).toEqual(['week_startfunction'])
    expect(screen.getByRole('region', { name: 'Help' })).toHaveTextContent('The Monday of the date’s week.')
    await user.keyboard('{Escape}')
    await typeAfter(user, field, '"that": "x && week_', '{Backspace}{Backspace}{Backspace}{Backspace}{Backspace}equals_')
    expect(options()).toEqual(['equals_ignore_casefunction'])
    await user.keyboard('{Escape}')
    await typeAfter(user, field, '"message": "m"', ', "as_')
    expect(options()).toEqual(['as_writtenkey'])
  })

  it('FR619_render_inputs: a template rule’s inputs suggest parse_error and the template suggests its inputs and md()', async () => {
    const { user, field } = await openEditor({ inputs: { fit: { artifact: 'fit' } }, format: 'markdown', template: 'x' }, 'render')
    const template = screen.getByLabelText<HTMLTextAreaElement>('Template')
    template.focus()
    template.setSelectionRange(1, 1)
    await user.keyboard(' {{{{ f')
    expect(options()).toEqual(['fitinput', 'firstfunction'])
    await user.keyboard('{Escape}{Backspace}m')
    expect(options()).toEqual(['mdfunction'])
    expect(screen.getByRole('region', { name: 'Template: help' })).toHaveTextContent('inserts the text as Markdown, as it is')
    await user.keyboard('{Escape}')

    await typeAfter(user, field, '"fit": {', ' "parse_')
    expect(options()).toEqual(['parse_errorkey'])
    expect(screen.getByRole('region', { name: 'Inputs and let: help' })).toHaveTextContent('why an artefact’s current version couldn’t be read as JSON')
  })
})
