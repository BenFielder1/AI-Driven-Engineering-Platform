import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { fixtures, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

const onGemini = () => fixtures.agent('writer', { title: 'Writer', model: 'gemini-4-carbon', llm: { provider: 'gemini', model: 'gemini-4-carbon' } })
const legacy = () =>
  fixtures.agent('writer', {
    title: 'Writer',
    model: 'house-model-7',
    llm: null,
    llmWarning: "house-model-7 isn't in the model catalog, so it runs on the project's provider.",
  })

describe('FR-609: an LLM per pack agent', ROUTE_TESTS, () => {
  it('FR609_new_agent_uses_the_project_default: no free-text model field, and the create sends llm null', async () => {
    const { project } = userPackMemberOf('owner')
    const { user } = await openEngine(`/engine/${project.id}/agents?new=1`)
    const llm = await screen.findByRole('combobox', { name: 'LLM' })
    expect(llm).toHaveValue('')
    expect(within(llm).getAllByRole('option')[0]).toHaveTextContent('Use project default')
    expect(screen.queryByRole('combobox', { name: 'Model' })).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Model (optional)')).not.toBeInTheDocument()

    await user.type(screen.getByLabelText('Key'), 'editor')
    await user.type(screen.getByLabelText('Title'), 'Editor')
    await user.type(screen.getByLabelText('Prompt'), 'Edit.')
    await user.click(screen.getByRole('button', { name: 'Create agent' }))
    await waitFor(() => {
      expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/agents`)).toHaveLength(1)
    })
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/agents`)[0]?.body).toMatchObject({ llm: null, model: null })
  })

  it('FR609_provider_and_model: choosing Gemini offers its catalog, and saving writes the choice to the pack', async () => {
    const { project, pack } = userPackMemberOf('contributor', { agents: [fixtures.agent('writer', { title: 'Writer' })] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    const llm = await screen.findByRole('combobox', { name: 'LLM' })
    await within(llm).findByRole('option', { name: 'Gemini' })
    await user.selectOptions(llm, 'gemini')
    const model = screen.getByRole('combobox', { name: 'Model' })
    expect(model).toHaveValue('gemini-4-carbon')
    await user.click(screen.getByRole('button', { name: 'Show the Model models' }))
    expect(within(screen.getByRole('listbox', { name: 'Model models' })).getAllByRole('option')[0]).toHaveAccessibleName(/^Gemini 4 Carbon/)
    await user.keyboard('{Escape}')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)).toHaveLength(1)
    })
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)[0]?.body).toMatchObject({
      llm: { provider: 'gemini', model: 'gemini-4-carbon' },
    })
    expect(userPacksDb.packs.find((p) => p.id === pack.id)?.agents[0]?.llm).toEqual({ provider: 'gemini', model: 'gemini-4-carbon' })
  })

  it('FR609_back_to_the_project_default_sends_useProjectDefault', async () => {
    const { project, pack } = userPackMemberOf('contributor', { agents: [onGemini()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    const llm = await screen.findByRole('combobox', { name: 'LLM' })
    await within(llm).findByRole('option', { name: 'Gemini' })
    await user.selectOptions(llm, '')
    expect(screen.queryByRole('combobox', { name: 'Model' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)).toHaveLength(1)
    })
    const body = requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)[0]?.body
    expect(body).toMatchObject({ useProjectDefault: true, model: null })
    expect(body).not.toHaveProperty('llm')
    expect(userPacksDb.packs.find((p) => p.id === pack.id)?.agents[0]?.llm).toBeNull()
  })

  it('FR609_a_chosen_provider_needs_a_model', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [onGemini()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    await user.clear(await screen.findByRole('combobox', { name: 'Model' }))
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findAllByText('Choose a model, or use the project default.')).not.toHaveLength(0)
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)).toHaveLength(0)
  })

  it('FR609_saved_model_without_a_provider_is_kept_with_the_warning', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [legacy()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    const llm = await screen.findByRole('combobox', { name: 'LLM' })
    expect(llm).toHaveValue('legacy')
    expect(within(llm).getByRole('option', { name: 'Keep house-model-7 (not matched to a provider)' })).toBeInTheDocument()
    expect(screen.getByText("house-model-7 isn't in the model catalog, so it runs on the project's provider.")).toBeInTheDocument()

    // Saving another field keeps the model as it was (no llm sent).
    await user.type(screen.getByLabelText('Prompt'), ' More.')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)).toHaveLength(1)
    })
    const body = requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)[0]?.body
    expect(body).toMatchObject({ model: 'house-model-7' })
    expect(body).not.toHaveProperty('llm')
  })

  it('FR609_read_only_and_role_card: a Viewer sees the choice, and the role card shows the provider and model', async () => {
    const { project } = userPackMemberOf('viewer', { agents: [onGemini()] })
    await openEngine(`/engine/${project.id}/agents/writer`)
    expect(await screen.findByTestId('agent-llm')).toHaveTextContent('Geminigemini-4-carbon')
    expect(screen.queryByRole('combobox', { name: 'LLM' })).not.toBeInTheDocument()

    const list = await openEngine(`/engine/${project.id}/agents`).then(() => screen.findByRole('list', { name: 'Agents' }))
    expect(list).toHaveTextContent('gemini-4-carbon · Gemini')
  })

  it.each(THEMES)('FR609_axe_%s: the agent editor with an LLM choice and a warning has no axe violations', async (theme) => {
    setTheme(theme)
    const { project } = userPackMemberOf('contributor', { agents: [legacy()] })
    const { container } = await openEngine(`/engine/${project.id}/agents/writer`)
    await screen.findByRole('combobox', { name: 'LLM' })
    expect(await axeViolations(container)).toEqual([])
  })
})
