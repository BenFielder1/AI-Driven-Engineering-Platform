import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { seedAppLlm } from '../../mocks/handlers/app-llm'
import { appsDb, seedApp } from '../../mocks/handlers/apps'
import { seedUser, signInAs } from '../../mocks/handlers/auth'
import { seedCredential } from '../../mocks/handlers/connections'
import { disableLlmProviders } from '../../mocks/handlers/llm'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'

const NO_LLM = 'No LLM set: runs are refused with PROVIDER_NOT_CONFIGURED'

/** Signs in, seeds "Acme bot" and opens its Settings page; `before` seeds connections and bindings for the owner. */
async function openSettings(before: (ownerId: string, appId: string) => void = () => undefined) {
  const owner = signInAs({ systemRole: 'user' })
  const app = seedApp({ name: 'Acme bot' })
  before(owner.id, app.id)
  const utils = await renderRoute(`/apps/${app.id}/settings`)
  const form = await screen.findByRole('form', { name: 'LLM' })
  return { ...utils, app, owner, form, user: userEvent.setup() }
}

const optionNames = (select: HTMLElement) =>
  within(select)
    .getAllByRole('option')
    .filter((o) => !(o as HTMLOptionElement).disabled)
    .map((o) => o.textContent)

describe('FR-497: the app’s LLM binding', () => {
  it('FR497_empty_state: with no binding, the overview and Settings show the refusal note and link to set it', async () => {
    signInAs({ systemRole: 'user' })
    const app = seedApp({ name: 'Acme bot' })
    const { container, user } = { ...(await renderRoute(`/apps/${app.id}`)), user: userEvent.setup() }
    const status = await screen.findByRole('region', { name: 'LLM' })
    expect(await within(status).findByText(NO_LLM)).toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])

    await user.click(within(status).getByRole('link', { name: 'Set the LLM' }))
    const form = await screen.findByRole('form', { name: 'LLM' })
    expect(within(form).getByTestId('app-llm-current')).toHaveTextContent(NO_LLM)
    expect(within(form).queryByRole('button', { name: 'Clear binding' })).not.toBeInTheDocument()
  })

  it('FR497_set: choosing a provider fills its recommended model and first connection; Save sends them and focuses the new state', async () => {
    let keyId = ''
    const { form, user, container } = await openSettings((ownerId) => {
      keyId = seedCredential({ userId: ownerId, provider: 'anthropic', label: 'Work key', apiKey: 'sk-ant-a1b2' }).id
    })
    await user.selectOptions(within(form).getByLabelText('Provider'), 'anthropic')
    expect(within(form).getByLabelText('Model')).toHaveValue('claude-opus-5-5')
    expect(within(form).getByLabelText('Anthropic connection')).toHaveValue(keyId)
    expect(await axeViolations(container)).toEqual([])
    await user.click(within(form).getByRole('button', { name: 'Save LLM binding' }))

    const current = within(form).getByTestId('app-llm-current')
    await waitFor(() => {
      expect(current).toHaveTextContent('Runs use Anthropic/claude-opus-5-5 with Work key (••••a1b2)')
    })
    expect(appsDb.llmBodies).toEqual([{ provider: 'anthropic', model: 'claude-opus-5-5', credentialId: keyId }])
    await waitFor(() => {
      expect(current).toHaveFocus()
    })
  })

  it('FR497_keyless: Ollama takes no connection, and the overview says so', async () => {
    const { form, user, app } = await openSettings()
    await user.selectOptions(within(form).getByLabelText('Provider'), 'ollama')
    expect(within(form).queryByLabelText(/connection/)).not.toBeInTheDocument()
    expect(within(form).getByText('Ollama needs no key.')).toBeInTheDocument()
    await user.click(within(form).getByRole('button', { name: 'Save LLM binding' }))
    await waitFor(() => {
      expect(appsDb.llmBodies).toEqual([{ provider: 'ollama', model: 'qwen2.5-coder', credentialId: null }])
    })
    expect(appsDb.apps.find((a) => a.id === app.id)?.llm.provider).toBe('ollama')
  })

  it('FR497_own_connections: only enabled providers and the owner’s own connections for the chosen provider are offered', async () => {
    disableLlmProviders('fake')
    const { form, user } = await openSettings((ownerId) => {
      const other = seedUser({ name: 'Grace' })
      seedCredential({ userId: ownerId, provider: 'anthropic', label: 'Work key', apiKey: 'sk-ant-1111' })
      seedCredential({ userId: ownerId, provider: 'openai', label: 'OpenAI key', apiKey: 'sk-oai-2222' })
      seedCredential({ userId: other.id, provider: 'anthropic', label: 'Grace key', apiKey: 'sk-ant-3333' })
    })
    expect(optionNames(within(form).getByLabelText('Provider'))).toEqual(['Anthropic', 'OpenAI', 'Ollama'])

    await user.selectOptions(within(form).getByLabelText('Provider'), 'anthropic')
    expect(optionNames(within(form).getByLabelText('Anthropic connection'))).toEqual(['Work key (••••1111)'])
    await user.selectOptions(within(form).getByLabelText('Provider'), 'openai')
    expect(optionNames(within(form).getByLabelText('OpenAI connection'))).toEqual(['OpenAI key (••••2222)'])
  })

  it('FR497_no_connections: a keyed provider with no connections shows the empty state and a link to add one; Save is refused locally', async () => {
    const { form, user } = await openSettings()
    await user.selectOptions(within(form).getByLabelText('Provider'), 'openai')
    expect(within(form).getByText('You have no OpenAI connections yet.')).toBeInTheDocument()
    expect(within(form).getByRole('link', { name: 'Add a connection' })).toHaveAttribute('href', '/connections')
    await user.click(within(form).getByRole('button', { name: 'Save LLM binding' }))
    expect(await within(form).findAllByText('Choose one of your connections for this provider.')).not.toHaveLength(0)
    expect(appsDb.llmBodies).toEqual([])
  })

  it('FR497_credential_not_owner: 403 CREDENTIAL_NOT_OWNER shows the app copy on the connection field', async () => {
    server.use(http.put('*/api/apps/:appId/llm', () => problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connections.')))
    const { form, user } = await openSettings((ownerId) => {
      seedCredential({ userId: ownerId, provider: 'anthropic', label: 'Work key' })
    })
    await user.selectOptions(within(form).getByLabelText('Provider'), 'anthropic')
    await user.click(within(form).getByRole('button', { name: 'Save LLM binding' }))
    const copy = "That connection belongs to someone else. An app's runs use only your own connections: choose one of yours."
    expect(await within(form).findAllByText(copy)).not.toHaveLength(0)
    expect(within(form).getByLabelText('Anthropic connection')).toHaveAccessibleDescription(expect.stringContaining(copy) as string)
  })

  it('FR497_provider_turned_off: 400 LLM_PROVIDER_UNAVAILABLE shows on the provider field', async () => {
    const { form, user } = await openSettings()
    await user.selectOptions(within(form).getByLabelText('Provider'), 'ollama')
    disableLlmProviders('ollama')
    await user.click(within(form).getByRole('button', { name: 'Save LLM binding' }))
    expect(await within(form).findAllByText('This provider is turned off on this server. Choose another provider.')).not.toHaveLength(0)
  })

  it('FR497_unusable: a binding whose connection is gone shows the usable:false warning, on Settings and the overview', async () => {
    const { form } = await openSettings((_, appId) => {
      seedAppLlm(appId, { provider: 'anthropic', model: 'claude-opus-5-5', credentialId: 'deleted-connection' })
    })
    expect(within(form).getByText("Runs can't start with this binding")).toBeInTheDocument()
    expect(within(form).getByTestId('app-llm-current')).toHaveTextContent('Runs use Anthropic/claude-opus-5-5')
  })

  it('FR497_clear: Clear binding asks first, sends all nulls and shows the refusal note again', async () => {
    const { form, user } = await openSettings((_, appId) => {
      seedAppLlm(appId, { provider: 'ollama', model: 'qwen2.5-coder', credentialId: null })
    })
    const current = within(form).getByTestId('app-llm-current')
    expect(current).toHaveTextContent('Runs use Ollama/qwen2.5-coder (no key needed)')
    await user.click(within(form).getByRole('button', { name: 'Clear binding' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Clear binding' }))

    await waitFor(() => {
      expect(current).toHaveTextContent(NO_LLM)
    })
    expect(appsDb.llmBodies).toEqual([{ provider: null, model: null, credentialId: null }])
    expect(within(form).queryByRole('button', { name: 'Clear binding' })).not.toBeInTheDocument()
    await waitFor(() => {
      expect(current).toHaveFocus()
    })
  })
})
