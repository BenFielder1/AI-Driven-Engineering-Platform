import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'

import { brandIcons, llmProviderIcons, ProviderIcon } from '../../components/brand-icons'
import { signInAs } from '../../mocks/handlers/auth'
import { connectionsDb, seedCredential } from '../../mocks/handlers/connections'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { llmProviderLabels, llmProviderValues } from '../projects/llm-provider-labels'
import { llmKeyHelp } from './llm-key-help'

afterEach(() => {
  setTheme('light')
})

function signInAda() {
  return signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
}

async function openAddKey() {
  await renderRoute('/settings/connections')
  await screen.findByRole('heading', { level: 1, name: 'Connections' })
  const user = userEvent.setup()
  await user.click(screen.getByRole('button', { name: 'Add key' }))
  const dialog = await screen.findByRole('dialog', { name: 'Add an LLM key' })
  return { user, dialog }
}

const markPath = (element: Element) => element.querySelector('svg[aria-hidden="true"] path')?.getAttribute('d')

describe('FR-598 the new LLM providers', () => {
  it('FR598_provider_options: "Add an LLM key" offers the six hosted providers, never Ollama or Fake', async () => {
    signInAda()
    const { dialog } = await openAddKey()
    const provider = within(dialog).getByLabelText('Provider')
    await waitFor(() => {
      expect(within(provider).getAllByRole('option').map((o) => o.textContent)).toEqual([
        'Anthropic',
        'OpenAI',
        'Gemini',
        'Grok (xAI)',
        'Mistral',
        'OpenRouter',
      ])
    })
  })

  it.each([
    ['gemini', 'Google AI Studio', 'https://aistudio.google.com/apikey'],
    ['xai', 'the xAI Console', 'https://console.x.ai'],
    ['mistral', 'the Mistral console', 'https://console.mistral.ai/api-keys'],
    ['openrouter', 'OpenRouter', 'https://openrouter.ai/settings/keys'],
  ] as const)('FR598_key_help_%s: the key hint and where to get a key follow the provider', async (provider, where, url) => {
    signInAda()
    const { user, dialog } = await openAddKey()
    await user.selectOptions(within(dialog).getByLabelText('Provider'), provider)

    expect(within(dialog).getByLabelText('API key')).toHaveAccessibleDescription(
      `${llmKeyHelp[provider].hint} Only its last 4 characters are shown after saving.`,
    )
    const link = within(within(dialog).getByTestId('llm-key-source')).getByRole('link')
    expect(link.textContent).toBe(`${where} (opens in a new tab)`)
    expect(link).toHaveAttribute('href', url)
    expect(link).toHaveAttribute('target', '_blank')
    expect(link).toHaveAttribute('rel', 'noopener noreferrer')
  })

  it('FR598_add_gemini_key: a Gemini key is checked, saved and listed with the Gemini mark', async () => {
    signInAda()
    const { user, dialog } = await openAddKey()
    await user.selectOptions(within(dialog).getByLabelText('Provider'), 'gemini')
    await user.type(within(dialog).getByLabelText('Label'), 'Studio key')
    await user.type(within(dialog).getByLabelText('API key'), 'AIzaSyTest9z9z')
    await user.click(within(dialog).getByRole('button', { name: 'Add key' }))

    expect(await screen.findByText('"Studio key" added and checked.')).toBeInTheDocument()
    expect(connectionsDb.credentials[0]).toMatchObject({ provider: 'gemini', label: 'Studio key', last4: '9z9z' })
    const row = screen.getByRole('listitem', { name: 'Gemini key Studio key' })
    expect(markPath(row)).toBe(brandIcons.gemini)
  })

  it('FR598_FR594_icons: Gemini, Mistral and OpenRouter use their Simple Icons marks; OpenAI and xAI a neutral icon', () => {
    expect(Object.keys(llmProviderIcons).sort()).toEqual([...llmProviderValues].sort())
    for (const provider of ['gemini', 'mistral', 'openrouter'] as const) {
      const { container, unmount } = render(<ProviderIcon icon={llmProviderIcons[provider]} />)
      expect(container.querySelector('svg'), provider).toHaveAttribute('fill', 'currentColor')
      expect(markPath(container), provider).toBe(brandIcons[provider])
      unmount()
    }
    for (const provider of ['openai', 'xai'] as const) {
      const { container, unmount } = render(<ProviderIcon icon={llmProviderIcons[provider]} />)
      expect(container.querySelector('svg')?.getAttribute('class'), provider).toContain('lucide')
      unmount()
    }
  })

  it.each(THEMES.map((t) => [t]))('FR598_axe_%s: the LLM card with every hosted provider’s key has no axe violations', async (theme) => {
    setTheme(theme)
    const me = signInAda()
    for (const provider of ['anthropic', 'openai', 'gemini', 'xai', 'mistral', 'openrouter'] as const) {
      seedCredential({ userId: me.id, provider, label: `${llmProviderLabels[provider]} key`, apiKey: `key-${provider}-1234` })
    }
    await renderRoute('/settings/connections')
    const list = await screen.findByRole('list', { name: 'Your LLM keys' })
    expect(within(list).getAllByRole('listitem')).toHaveLength(6)
    expect(await axeViolations(screen.getByRole('region', { name: 'LLM providers' }))).toEqual([])
  })
})
