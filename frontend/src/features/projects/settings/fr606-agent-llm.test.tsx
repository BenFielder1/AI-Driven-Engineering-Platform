import { screen, within } from '@testing-library/react'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { seedUser, signInAs } from '../../../mocks/handlers/auth'
import { seedCredential } from '../../../mocks/handlers/connections'
import { llmRefused } from '../../../mocks/handlers/project-llm'
import { seedProject } from '../../../mocks/handlers/projects'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { openSettings, requestsTo, signInAsOwner } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../../pack-builder/pack-builder.test-utils'

const buildAgents = ['Idea refinement', 'Spec generator', 'Plan generator', 'Code generator', 'Code review', 'Stack analyst']

/** Ada (Owner) with an Anthropic key and a Gemini key; Settings → LLM of a new Build project. */
async function openAsOwner(extra?: (me: string) => void) {
  const me = signInAsOwner()
  seedCredential({ userId: me.id, provider: 'anthropic', label: 'Work key', apiKey: 'sk-ant-zzzza1b2' })
  seedCredential({ userId: me.id, provider: 'gemini', label: 'Gemini key', apiKey: 'gm-zzzz7777' })
  extra?.(me.id)
  const utils = await openSettings('llm', seedProject())
  await screen.findByRole('heading', { name: 'LLM' })
  await screen.findByRole('combobox', { name: 'Code review' })
  return utils
}

const save = async (user: Awaited<ReturnType<typeof openAsOwner>>['user']) => {
  await user.click(screen.getByRole('button', { name: 'Save LLM settings' }))
}

describe('Settings → LLM: a model per agent (FR-606, FR-607, FR-608)', () => {
  it('FR606_agents_follow_the_default: every agent starts on Use project default, and a save sends no choice of its own', async () => {
    const { user, project } = await openAsOwner()

    for (const name of buildAgents) {
      expect(screen.getByRole('combobox', { name })).toHaveValue('')
      expect(within(screen.getByRole('combobox', { name })).getAllByRole('option')[0]).toHaveTextContent('Use project default')
      expect(screen.queryByRole('combobox', { name: `${name} model` })).not.toBeInTheDocument()
    }
    expect(screen.getByText('Build fix uses the same choice.')).toBeInTheDocument()

    const model = screen.getByRole('combobox', { name: 'Default model' })
    await user.clear(model)
    await user.type(model, 'claude-sonnet-5-5')
    await save(user)

    expect(await screen.findByText('LLM settings saved.')).toBeInTheDocument()
    const body = requestsTo('PATCH', '/settings/llm').at(-1)?.body
    expect(body).toMatchObject({ defaultModel: 'claude-sonnet-5-5', agents: {} })
    expect(body).not.toHaveProperty('modelsByAgent')
    expect(project.llm.agents).toEqual({})
  })

  it('FR606_read_only_members_see_each_agent_on_the_default_or_its_own_choice', async () => {
    const grace = seedUser({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
    const ada = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedProject({ members: [{ userId: grace.id, role: 'owner' }, { userId: ada.id, role: 'viewer' }] })
    project.llm.agents = { plan_generator: { provider: 'gemini', model: 'gemini-4-carbon' } }
    await openSettings('llm', project)

    const agents = await screen.findByTestId('llm-agents-read-only')
    expect(within(agents).getByText('Plan generator').nextElementSibling).toHaveTextContent('Geminigemini-4-carbon')
    expect(within(agents).getByText('Code review').nextElementSibling).toHaveTextContent('Use project default')
    expect(screen.getByTestId('llm-connection-gemini-read-only')).toHaveTextContent('Used by Plan generator.')
    expect(screen.queryByRole('combobox')).not.toBeInTheDocument()
  })

  it('FR607_only_keyed_providers_are_offered_with_a_link_to_add_a_key', async () => {
    await openAsOwner()

    const options = within(screen.getByRole('combobox', { name: 'Plan generator' })).getAllByRole('option')
    expect(options.map((o) => o.textContent)).toEqual(['Use project default', 'Anthropic', 'Gemini', 'Ollama', 'Fake (testing)'])
    expect(screen.getByRole('link', { name: 'Add a key' })).toHaveAttribute('href', '/settings/connections')
  })

  it('FR607_per_agent_choice_saves: the planner on Gemini binds the Gemini connection; the rest stay on the default', async () => {
    const { user, project } = await openAsOwner()

    await user.selectOptions(screen.getByRole('combobox', { name: 'Plan generator' }), 'gemini')
    const model = screen.getByRole('combobox', { name: 'Plan generator model' })
    expect(model).toHaveValue('gemini-4-carbon')
    // The other provider's connection is listed with the agents on it.
    const gemini = screen.getByTestId('llm-other-connection-gemini')
    expect(gemini).toHaveTextContent('Used by Plan generator.')
    await user.selectOptions(within(gemini).getByRole('combobox', { name: 'Gemini connection' }), 'Gemini key (••••7777)')
    await save(user)

    expect(await screen.findByText('LLM settings saved.')).toBeInTheDocument()
    const body = requestsTo('PATCH', '/settings/llm').at(-1)?.body
    expect(body).toMatchObject({
      agents: { plan_generator: { provider: 'gemini', model: 'gemini-4-carbon' } },
      connections: [{ provider: 'gemini' }],
    })
    expect(project.llm.agents).toEqual({ plan_generator: { provider: 'gemini', model: 'gemini-4-carbon' } })
    expect(project.llm.otherBindings?.gemini).toMatchObject({ label: 'Gemini key', last4: '7777' })
    expect(await screen.findByTestId('llm-binding-gemini')).toHaveTextContent('Gemini · connected by Ada Lovelace (••••7777)')
    // Back to the default: the choice is dropped on the next save.
    await user.selectOptions(screen.getByRole('combobox', { name: 'Plan generator' }), '')
    await save(user)
    expect(await screen.findAllByText('LLM settings saved.')).not.toHaveLength(0)
    expect(requestsTo('PATCH', '/settings/llm').at(-1)?.body).toMatchObject({ agents: {} })
  })

  it('FR607_a_chosen_provider_needs_a_model', async () => {
    const { user } = await openAsOwner()
    await user.selectOptions(screen.getByRole('combobox', { name: 'Code review' }), 'anthropic')
    await user.clear(screen.getByRole('combobox', { name: 'Code review model' }))
    await save(user)

    expect(await screen.findByRole('link', { name: 'Choose a model for Code review.' })).toHaveAttribute('href', '#llm-agent-code_review-model')
    expect(requestsTo('PATCH', '/settings/llm')).toHaveLength(0)
  })

  it('FR610_settings_refusal_lands_on_the_agent: PROVIDER_NOT_CONFIGURED names Code review and OpenAI', async () => {
    const { user } = await openAsOwner()
    server.use(
      http.patch('*/api/projects/:id/settings/llm', () =>
        llmRefused('PROVIDER_NOT_CONFIGURED', [{ agent: 'code_review', provider: 'openai', model: 'gpt-6.2-sol' }]),
      ),
    )
    await user.selectOptions(screen.getByRole('combobox', { name: 'Code review' }), 'gemini')
    await save(user)

    const message = 'Code review runs on OpenAI, which has no usable connection in this project.'
    expect(await screen.findByRole('link', { name: message })).toHaveAttribute('href', '#llm-agent-code_review-provider')
    expect(screen.getByRole('combobox', { name: 'Code review' })).toHaveAttribute('aria-invalid', 'true')
  })

  it.each(THEMES)('FR607_axe_%s: the LLM settings with an agent on its own provider have no axe violations', async (theme) => {
    setTheme(theme)
    const { user, container } = await openAsOwner()
    await user.selectOptions(screen.getByRole('combobox', { name: 'Plan generator' }), 'gemini')
    expect(await axeViolations(container)).toEqual([])
  })
})

describe('Engine project → Settings → LLM (FR-608)', () => {
  it('FR608_no_build_agents: the default and the connection of the provider its pack agents use, and no Build agent', async () => {
    const { project, user: me } = userPackMemberOf('owner', {
      agents: [fixtures.agent('writer', { llm: { provider: 'gemini', model: 'gemini-4-carbon' } }), fixtures.agent('editor')],
    })
    seedCredential({ userId: me.id, provider: 'gemini', label: 'Gemini key', apiKey: 'gm-zzzz7777' })
    const { container } = await openEngine(`/engine/${project.id}/settings/llm`)

    expect(await screen.findByRole('combobox', { name: 'Default model' })).toBeInTheDocument()
    for (const name of buildAgents) {
      expect(screen.queryByRole('combobox', { name })).not.toBeInTheDocument()
      expect(screen.queryByText(name)).not.toBeInTheDocument()
    }
    expect(screen.queryByText('Model per agent')).not.toBeInTheDocument()
    expect(screen.getByTestId('llm-engine-note')).toHaveTextContent("set in the pack's agent editor")
    const gemini = screen.getByTestId('llm-other-connection-gemini')
    expect(gemini).toHaveTextContent('Used by Writer.')
    expect(within(gemini).getByRole('combobox', { name: 'Gemini connection' })).toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])
  })
})
