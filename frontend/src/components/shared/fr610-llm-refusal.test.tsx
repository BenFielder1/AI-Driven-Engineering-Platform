import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'

import { installRunControlMocks, memberOf, renderPipeline } from '../../engine/run-control/pipeline-harness.test-utils'
import { ApiError, errorMessage, nextStepFor } from '../../lib/errors'
import { lockArtifact, seedGate } from '../../mocks/handlers/lifecycle'
import { llmDb } from '../../mocks/handlers/llm'
import { signInAs } from '../../mocks/handlers/auth'
import { seedFixtureRun } from '../../mocks/handlers/pipeline-seeds'
import { llmRefused } from '../../mocks/handlers/project-llm'
import { seedEngineProject } from '../../mocks/handlers/projects'
import { server } from '../../mocks/server'
import { seedProjectAs } from '../../test/artifacts'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { requestsTo } from '../../test/project-settings'
import { openOverviewAs } from '../../test/overview'
import { renderRoute } from '../../test/render'

const codeReviewOnOpenAI = { agent: 'code_review', provider: 'openai', model: 'gpt-6.2-sol' }

/** A contributor's Build project in Refinement whose refinement agent is set to OpenAI with no connection bound. */
async function refusedRefinement() {
  const project = seedProjectAs('contributor', (p) => {
    p.currentPhase = 'refinement'
    p.llm.agents = { idea_refinement: { provider: 'openai', model: 'gpt-6.2-sol' } }
  })
  const utils = await renderRoute(`/build/${project.id}/refinement`)
  await screen.findByRole('heading', { level: 2, name: 'Refinement' })
  const user = userEvent.setup()
  await user.click(await screen.findByRole('button', { name: 'Start refinement' }))
  return { ...utils, user, project, refusal: await screen.findByTestId('llm-refusal') }
}

describe('FR-610: a run start refused for its agents’ LLM', () => {
  beforeEach(() => {
    installRunControlMocks()
  })

  it('FR610_copy: each named agent gets a line; MODEL_UNAVAILABLE uses the §6 copy', () => {
    const model = new ApiError({
      status: 409,
      errorCode: 'MODEL_UNAVAILABLE',
      agents: [{ agent: 'plan_generator', provider: 'anthropic', model: 'claude-haiku-4-5' }],
    })
    expect(errorMessage(model)).toBe("claude-haiku-4-5 isn't available. Choose another model for Plan generator.")
    const provider = new ApiError({ status: 409, errorCode: 'PROVIDER_NOT_CONFIGURED', agents: [codeReviewOnOpenAI] })
    expect(errorMessage(provider, 'startReview')).toBe('Code review runs on OpenAI, which has no usable connection in this project.')
    expect(nextStepFor(provider)).toMatch(/bind a connection for each provider in Settings → LLM/)
    // Without the agents, the generic copy stays.
    expect(errorMessage(new ApiError({ status: 409, errorCode: 'MODEL_UNAVAILABLE' }))).toBe(
      "A chosen model isn't available. Choose another model.",
    )
  })

  it('FR610_build_start_refused: the refinement start lists the agent and provider, with links to fix it', async () => {
    const { project, refusal } = await refusedRefinement()

    expect(refusal).toHaveTextContent("We couldn't start the round")
    const items = within(refusal).getAllByRole('listitem')
    expect(items.map((li) => li.textContent)).toEqual([
      'Idea refinement runs on OpenAI, which has no usable connection in this project.',
    ])
    expect(within(refusal).getByRole('link', { name: 'Open LLM settings' })).toHaveAttribute(
      'href',
      `/build/${project.id}/settings/llm`,
    )
    expect(within(refusal).getByRole('link', { name: 'Add a key in Connections' })).toHaveAttribute('href', '/settings/connections')
    expect(refusal).toHaveTextContent('Nothing was started.')
    expect(requestsTo('POST', '/refinement/run')).toHaveLength(1)
  })

  it.each(THEMES)('FR610_axe_%s: the refusal has no axe violations', async (theme) => {
    setTheme(theme)
    const { container } = await refusedRefinement()
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR610_engine_start_refused: a retired model names each agent; outside an editable pack it links Settings → LLM', async () => {
    const { project, access } = memberOf('contributor')
    server.use(
      http.post('*/api/projects/:id/pipeline-runs', () =>
        llmRefused('MODEL_UNAVAILABLE', [
          { agent: 'market-researcher', provider: 'anthropic', model: 'claude-haiku-4-5' },
          { agent: 'writer', provider: 'gemini', model: 'gemini-3.8-flash' },
        ]),
      ),
    )
    const { user } = await renderPipeline(project.id, access)
    await user.click(await screen.findByRole('button', { name: 'Start run' }))
    const dialog = within(await screen.findByRole('dialog', { name: 'Start a run' }))
    await user.click(await dialog.findByRole('textbox', { name: 'Session log (JSON)' }))
    await user.paste('{"sessions":[{"date":"2026-11-23","type":"tempo","intensity":"hard","rpe":7}]}')
    await user.click(dialog.getByRole('button', { name: 'Start run' }))

    const refusal = await dialog.findByTestId('llm-refusal')
    expect(within(refusal).getAllByRole('listitem').map((li) => li.textContent)).toEqual([
      "claude-haiku-4-5 isn't available. Choose another model for Market researcher.",
      "gemini-3.8-flash isn't available. Choose another model for Writer.",
    ])
    // An official pack's agents (or the project default) are fixed in Settings → LLM, not an agent editor.
    expect(within(refusal).queryByRole('link', { name: /^Edit / })).not.toBeInTheDocument()
    expect(within(refusal).getByRole('link', { name: 'Open LLM settings' })).toHaveAttribute('href', `/engine/${project.id}/settings/llm`)
    expect(within(refusal).queryByRole('link', { name: 'Add a key in Connections' })).not.toBeInTheDocument()
    await waitFor(() => {
      expect(screen.getByRole('dialog', { name: 'Start a run' })).toBeInTheDocument()
    })
  })

  it('FR610_default_provider_without_a_connection: the start names each agent on the default with its provider', async () => {
    llmDb.checkDefaultProvider = true
    const project = seedProjectAs('contributor', (p) => {
      p.currentPhase = 'refinement'
    })
    await renderRoute(`/build/${project.id}/refinement`)
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Start refinement' }))
    const refusal = await screen.findByTestId('llm-refusal')
    expect(within(refusal).getAllByRole('listitem').map((li) => li.textContent)).toEqual([
      'Idea refinement runs on Anthropic, which has no usable connection in this project.',
    ])
  })

  it('FR610_gate_approval_refused: approving a Build gate whose next agents can’t run shows the list in the dialog', async () => {
    const { user, project } = await openOverviewAs('owner', { currentPhase: 'specification' }, (p) => {
      lockArtifact(p, 'technical_specification')
      seedGate(p, { type: 'spec_approval' })
    })
    server.use(
      http.post('*/api/pipeline-runs/:runId/gates/:gateId/approve', () =>
        llmRefused('PROVIDER_NOT_CONFIGURED', [{ agent: 'plan_generator', provider: 'gemini', model: 'gemini-4-carbon' }]),
      ),
    )
    const list = screen.getByRole('list', { name: 'Pending gates' })
    const gate = within(list).getByRole('heading', { name: 'Specification approval' }).closest('li') as HTMLElement
    await user.click(within(gate).getByRole('button', { name: 'Approve' }))
    const dialog = within(await screen.findByRole('dialog', { name: 'Approve specification approval?' }))
    await user.click(dialog.getByRole('button', { name: 'Approve' }))

    const refusal = await dialog.findByTestId('llm-refusal')
    expect(refusal).toHaveTextContent("We couldn't approve the gate")
    expect(refusal).toHaveTextContent('Plan generator runs on Gemini, which has no usable connection in this project.')
    expect(refusal).toHaveTextContent('Your decision wasn’t recorded.')
    expect(within(refusal).getByRole('link', { name: 'Open LLM settings' })).toHaveAttribute('href', `/build/${project.id}/settings/llm`)
    expect(project.currentPhase).toBe('specification')
  })

  it('FR610_engine_gate_approval_refused: the gate inbox shows the refusal with the engine project’s links', async () => {
    const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedEngineProject({ name: 'Desk', packId: 'coach', members: [{ userId: me.id, role: 'owner' }] })
    seedFixtureRun(project)
    server.use(
      http.post('*/api/pipeline-runs/:runId/gates/:gateId/approve', () =>
        llmRefused('MODEL_UNAVAILABLE', [{ agent: 'writer', provider: 'anthropic', model: 'claude-haiku-4-5' }]),
      ),
    )
    await renderRoute('/gates')
    const user = userEvent.setup()
    const report = (await screen.findByRole('heading', { level: 2, name: 'Report approval' })).closest('li') as HTMLElement
    await user.click(await within(report).findByRole('button', { name: 'Approve' }))
    const dialog = within(await screen.findByRole('dialog'))
    await user.click(dialog.getByRole('button', { name: 'Approve' }))

    const refusal = await dialog.findByTestId('llm-refusal')
    expect(refusal).toHaveTextContent("claude-haiku-4-5 isn't available. Choose another model for Writer.")
    expect(within(refusal).getByRole('link', { name: 'Open LLM settings' })).toHaveAttribute('href', `/engine/${project.id}/settings/llm`)
  })
})
