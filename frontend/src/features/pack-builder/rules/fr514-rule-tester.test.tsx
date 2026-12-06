import { screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { currentUser } from '../../../mocks/handlers/auth'
import { problem } from '../../../mocks/handlers/problem'
import { fixtures, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

const citations = () => fixtures.rule('citations', { title: 'Citations' })
const s1 = 'S1: lines[1] is a claim with no fact'
const result = () => screen.getByRole('region', { name: 'Test result' })
/** The live region: only the one-line outcome is announced. */
const announced = () => screen.getByRole('status', { name: 'Test outcome' })

async function openRule(role: 'contributor' | 'owner' = 'contributor') {
  const { project, pack } = userPackMemberOf(role, { rules: [citations()] })
  const utils = await openEngine(`/engine/${project.id}/rules/citations`)
  await screen.findByRole('region', { name: 'Test the rule' })
  return { ...utils, project, pack }
}

describe('FR-514: examples and the rule tester', ROUTE_TESTS, () => {
  it('FR514_example_failed: a rule whose example now finds something shows RULE_EXAMPLE_FAILED naming the example, and Go to focuses it', async () => {
    userPacksDb.ruleRuns.citations = () => ({ findings: [s1] })
    const { user } = await openRule()
    const problems = await screen.findByRole('list', { name: 'Rule problems' })
    expect(problems).toHaveTextContent("examples.grounded: Example 'grounded' expects [] but the rule finds")
    expect(problems).toHaveTextContent("An example's findings don't match what the rule finds now.")
    expect(screen.getByText('This rule can’t run yet (1 problem)')).toBeInTheDocument()
    expect(screen.getByText('The rule doesn’t give these findings now.')).toBeInTheDocument()
    await user.click(within(problems).getByRole('button', { name: /Go to the example/ }))
    expect(screen.getByLabelText('Name of example 1')).toHaveFocus()
  })

  it('FR514_saved_example: a test of a saved example shows Failed, the findings beside the expected ones and the trace; announced politely', async () => {
    userPacksDb.ruleRuns.citations = () => ({ findings: [s1] })
    const { user, project } = await openRule()
    expect(screen.getByRole('radio', { name: 'A saved example' })).toBeChecked()
    expect(screen.getByLabelText('Example')).toHaveDisplayValue('grounded')
    await user.click(screen.getByRole('button', { name: 'Run test' }))
    await waitFor(() => {
      expect(announced()).toHaveTextContent('Failed: 1 finding; the example expects 0 findings.')
    })
    expect(announced()).toHaveAttribute('aria-live', 'polite')
    expect(within(announced()).queryByRole('table')).not.toBeInTheDocument()
    expect(within(within(result()).getByRole('list', { name: 'Findings' })).getByText(s1)).toBeInTheDocument()
    expect(within(result()).getByText('Failed')).toBeInTheDocument()
    const trace = within(result()).getByRole('table')
    expect(within(trace).getByText('checks[0].that')).toBeInTheDocument()
    expect(within(trace).getByText('size(l.factIds) > 0')).toBeInTheDocument()
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/rules/citations/test`)[0]?.body).toMatchObject({ example: 'grounded', inputs: null, type: 'check' })
  })

  it('FR514_pasted_inputs: the tester runs the unsaved definition on pasted inputs; bad JSON is caught before sending', async () => {
    const { user, project } = await openRule()
    await user.click(screen.getByRole('radio', { name: 'Sample inputs' }))
    const field = screen.getByRole('textbox', { name: 'Sample inputs' })
    await user.clear(field)
    field.focus()
    await user.paste('{ "script": ')
    await user.click(screen.getByRole('button', { name: 'Run test' }))
    expect(within(result()).getByText(/The sample inputs aren’t valid JSON/)).toBeInTheDocument()
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/rules/citations/test`)).toHaveLength(0)

    await user.clear(field)
    field.focus()
    await user.paste('{ "script": { "lines": [] }, "notes": { "facts": [] } }')
    const title = screen.getByLabelText('Definition')
    await user.type(title, ' ')
    await user.click(screen.getByRole('button', { name: 'Run test' }))
    await waitFor(() => {
      expect(announced()).toHaveTextContent('No findings.')
    })
    const body = requestsTo('POST', `/api/engine-projects/${project.id}/pack/rules/citations/test`)[0]?.body as Record<string, unknown>
    expect(body).toMatchObject({ example: null, inputs: { script: { lines: [] }, notes: { facts: [] } }, type: 'check' })
    expect(body.definition).toMatchObject({ checks: [{ id: 'S1' }, { id: 'S2' }] })
  })

  it('FR514_formula_error: a formula error shows with its position, the limit hit, a truncated value and the step count', async () => {
    userPacksDb.ruleRuns.citations = () => ({
      findings: ['citations: size expects a list'],
      error: { code: 'FORMULA_EVAL', message: 'size expects a list', position: 5 },
      limitHit: true,
      steps: 7,
      trace: [
        { path: 'checks[0].over', item: null, formula: 'script.lines', value: null, truncated: true, error: null },
        { path: 'checks[0].that', item: 'lines[0]', formula: 'size(l.factIds) > 0', value: null, truncated: false, error: { code: 'FORMULA_EVAL', message: 'size expects a list', position: 5 } },
      ],
    })
    const { user } = await openRule()
    await user.click(screen.getByRole('radio', { name: 'Sample inputs' }))
    await user.click(screen.getByRole('button', { name: 'Run test' }))
    expect(await within(result()).findByText('A formula failed')).toBeInTheDocument()
    expect(result()).toHaveTextContent('FORMULA_EVAL: size expects a list (character 6)')
    expect(within(result()).getByText('A limit stopped the rule')).toBeInTheDocument()
    expect(within(result()).getByText('7 steps')).toBeInTheDocument()
    const trace = within(result()).getByRole('table')
    expect(within(trace).getByText('Too large to show (over 16 KB)')).toBeInTheDocument()
    expect(within(trace).getByText('lines[0]')).toBeInTheDocument()
    expect(trace.querySelector('mark')?.textContent).toBe('l')
  })

  it('FR514_diagnostics_in_test: a definition problem in the editor comes back as diagnostics and nothing runs', async () => {
    const { user } = await openRule()
    const field = screen.getByLabelText<HTMLTextAreaElement>('Definition')
    const text = field.value.replace('size(l.factIds) > 0', 'size(l.factIds > 0')
    await user.clear(field)
    field.focus()
    await user.paste(text)
    await user.click(screen.getByRole('button', { name: 'Run test' }))
    expect(await within(result()).findByText('The rule didn’t run (1 problem)')).toBeInTheDocument()
    expect(result()).toHaveTextContent('checks[0].that, character 5: This bracket is never closed.')
  })

  it('FR514_rate_limited: the 11th test in a minute names the wait', async () => {
    const { user, project } = await openRule()
    for (let i = 0; i < 10; i++) {
      userPacksDb.ruleTests.push({ projectId: project.id, userId: currentUser()?.id ?? '', at: Date.now(), key: 'citations', body: { example: null, inputs: null, type: null, definition: null } })
    }
    await user.click(screen.getByRole('button', { name: 'Run test' }))
    expect(await within(result()).findByText("You've run a lot of rule tests in the last minute. Wait 30 seconds, then test again.")).toBeInTheDocument()
    expect(announced()).toHaveTextContent("The test didn't run. You've run a lot of rule tests")
  })

  it('FR514_examples_editor: add an example with expected findings and save it as [{ name, inputs, findings }]; 20 is the most', async () => {
    const { user, project } = await openRule()
    await user.click(screen.getByRole('button', { name: 'Add an example' }))
    await user.type(screen.getByLabelText('Name of example 2'), 'missing fact')
    const inputs = screen.getByLabelText('Inputs of missing fact')
    await user.clear(inputs)
    inputs.focus()
    await user.paste('{ "script": { "lines": [] } }')
    screen.getByLabelText('Expected findings of missing fact').focus()
    await user.paste(s1)
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/rules/citations`)).toHaveLength(1)
    })
    const body = requestsTo('PUT', `/api/engine-projects/${project.id}/pack/rules/citations`)[0]?.body as { examples: unknown[] }
    expect(body.examples[1]).toEqual({ name: 'missing fact', inputs: { script: { lines: [] } }, findings: [s1] })

    for (let i = 0; i < 18; i++) {
      await user.click(await screen.findByRole('button', { name: 'Add an example' }))
    }
    expect(screen.getByRole('button', { name: 'Add an example' })).toBeDisabled()
    expect(screen.getByText('A rule holds at most 20 examples.')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findAllByText('Give the example a name.')).toHaveLength(18)
  })

  it('FR514_example_problems: bad inputs show under that example’s Inputs; the API’s examples[n] problems land on the row', async () => {
    const { user, project } = await openRule()
    const inputs = screen.getByLabelText('Inputs of grounded')
    await user.clear(inputs)
    inputs.focus()
    await user.paste('[1]')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('The inputs are a JSON object by input name, such as { "doc": "…" }.')).toBeInTheDocument()
    expect(inputs).toHaveAttribute('aria-invalid', 'true')
    expect(screen.getByLabelText('Name of example 1')).not.toHaveAttribute('aria-invalid')
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/rules/citations`)).toHaveLength(0)

    server.use(
      http.put('*/api/engine-projects/:id/pack/rules/:key', () =>
        problem(400, 'VALIDATION', 'The rule has problems.', { errors: { 'examples[0].name': ["DEF_PARSE: Example name 'grounded' is used more than once."] } }),
      ),
    )
    await user.clear(inputs)
    inputs.focus()
    await user.paste('{}')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    const problems = await screen.findByRole('list', { name: 'Rule problems' })
    expect(problems).toHaveTextContent("examples[0].name: Example name 'grounded' is used more than once.")
    expect(screen.getByLabelText('Name of example 1')).toHaveAttribute('aria-invalid', 'true')
    await user.click(within(problems).getByRole('button', { name: /Go to the example/ }))
    expect(screen.getByLabelText('Name of example 1')).toHaveFocus()
  })

  it('FR514_remove_focus: removing an example moves the focus to the previous example’s name (or Add an example)', async () => {
    const { user } = await openRule()
    await user.click(screen.getByRole('button', { name: 'Add an example' }))
    await user.click(screen.getByRole('button', { name: 'Remove example 2' }))
    expect(screen.getByLabelText('Name of example 1')).toHaveFocus()
    await user.click(screen.getByRole('button', { name: 'Remove grounded' }))
    expect(screen.getByRole('button', { name: 'Add an example' })).toHaveFocus()
  })

  it('FR514_a11y: the tester with a result has no axe violations', async () => {
    userPacksDb.ruleRuns.citations = () => ({ findings: [s1] })
    const { user, container } = await openRule()
    await user.click(screen.getByRole('button', { name: 'Run test' }))
    await within(result()).findByText('Expected')
    expect(await axeViolations(container)).toEqual([])
  })
})
