import { screen, within } from '@testing-library/react'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { signInAs, seedUser } from '../../../mocks/handlers/auth'
import { bindCredential, seedCredential } from '../../../mocks/handlers/connections'
import { llmDb } from '../../../mocks/handlers/llm'
import { problem } from '../../../mocks/handlers/problem'
import { seedProject } from '../../../mocks/handlers/projects'
import { server } from '../../../mocks/server'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { openSettings, signInAsOwner } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../../pack-builder/pack-builder.test-utils'
import { formatModelDate } from '../model-options'

/** `YYYY-MM-DD`, `days` from today (UTC). */
const daysFromToday = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10)

/** Claude Opus 5.5 retires in 20 days (the API sets `retiringSoon` within 30). */
function opusRetiresIn20Days() {
  const retiresOn = daysFromToday(20)
  llmDb.catalogs.anthropic = llmDb.catalogs.anthropic.map((m) =>
    m.id === 'claude-opus-5-5' ? { ...m, retiresOn, retiringSoon: true } : m,
  )
  return `Retires ${formatModelDate(retiresOn)}`
}

describe('FR-603 retiring models are flagged in project settings and the pack builder', () => {
  it('FR603_settings_owner: the project’s current model shows "Retires {date}" next to the picker', async () => {
    const badge = opusRetiresIn20Days()
    signInAsOwner()
    await openSettings('llm', seedProject())
    await screen.findByRole('heading', { name: 'LLM' })

    const model = await screen.findByRole('combobox', { name: 'Default model' })
    expect(model).toHaveValue('claude-opus-5-5')
    expect(await screen.findByTestId('llm-default-model-summary')).toHaveTextContent(badge)
    expect(model).toHaveAccessibleDescription(expect.stringContaining(badge))
  })

  it('FR603_settings_read_only: members who can’t edit see the flag next to the current model', async () => {
    const badge = opusRetiresIn20Days()
    const grace = seedUser({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
    const ada = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedProject({
      members: [
        { userId: grace.id, role: 'owner' },
        { userId: ada.id, role: 'viewer' },
      ],
    })
    await openSettings('llm', project)
    await screen.findByRole('heading', { name: 'LLM' })

    const current = (await screen.findByText('Default model')).nextElementSibling
    expect(current).toHaveTextContent('claude-opus-5-5')
    expect(await within(current as HTMLElement).findByText(badge)).toBeInTheDocument()
  })

  it('FR603_settings_retired: a model past its date shows "Retired", and Tevrin keeps it (no automatic switch)', async () => {
    llmDb.catalogs.anthropic = llmDb.catalogs.anthropic.map((m) =>
      m.id === 'claude-haiku-4-5' ? { ...m, retiresOn: daysFromToday(-2), retired: true } : m,
    )
    signInAsOwner()
    const project = seedProject()
    project.llm.defaultModel = 'claude-haiku-4-5'
    await openSettings('llm', project)
    await screen.findByRole('heading', { name: 'LLM' })

    expect(await screen.findByRole('combobox', { name: 'Default model' })).toHaveValue('claude-haiku-4-5')
    expect(await screen.findByTestId('llm-default-model-summary')).toHaveTextContent('Retired')
  })

  it('FR603_pack_builder: the agent’s model picker flags a model retiring in 20 days', async () => {
    const badge = opusRetiresIn20Days()
    const { project } = userPackMemberOf('contributor', {
      agents: [fixtures.agent('writer', { model: 'claude-opus-5-5', llm: { provider: 'anthropic', model: 'claude-opus-5-5' } })],
    })
    await openEngine(`/engine/${project.id}/agents/writer`)

    // FR-609: the LLM field's model picker, for the agent's provider.
    expect(await screen.findByRole('combobox', { name: 'LLM' })).toHaveValue('anthropic')
    const model = await screen.findByRole('combobox', { name: 'Model' })
    expect(model).toHaveValue('claude-opus-5-5')
    expect(await screen.findByTestId('agent-llm-model-summary')).toHaveTextContent(badge)
  })

  it('FR603_no_list_for_another_owners_key: a co-Owner’s bound key is never asked for its models', async () => {
    const grace = seedUser({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
    const ada = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedProject({
      members: [
        { userId: grace.id, role: 'owner' },
        { userId: ada.id, role: 'owner' },
      ],
    })
    const graces = seedCredential({ userId: grace.id, label: 'Grace key', apiKey: 'sk-ant-xxxxa1b2' })
    bindCredential(project, graces)
    const own = seedCredential({ userId: ada.id, label: 'Ada key', apiKey: 'sk-ant-yyyyc3d4' })
    await openSettings('llm', project)
    await screen.findByRole('heading', { name: 'LLM' })

    expect(await screen.findByRole('combobox', { name: 'Default model' })).toHaveValue('claude-opus-5-5')
    expect(await screen.findByLabelText('Anthropic connection')).toHaveValue(graces.id)
    expect(llmDb.modelRequests.get(graces.id)).toBeUndefined()
    expect(llmDb.modelRequests.get(own.id)).toBeUndefined()
  })

  it('FR603_pack_builder_catalog_error: when the catalog can’t load, the agent editor says to enter a model id', async () => {
    server.use(http.get('*/api/llm/providers', () => problem(500, 'UPSTREAM_ERROR', 'Boom')))
    const { project } = userPackMemberOf('contributor', { agents: [fixtures.agent('writer')] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)

    expect(await screen.findByTestId('agent-model-catalog-error')).toHaveTextContent(
      "The model catalog couldn't load, so enter a model id.",
    )
    // Every provider is still offered, and the model id is typed.
    await user.selectOptions(screen.getByRole('combobox', { name: 'LLM' }), 'gemini')
    expect(screen.getByRole('combobox', { name: 'Model' })).toBeEnabled()
  })
})
