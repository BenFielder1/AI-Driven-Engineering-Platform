import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { contextualErrorMessages } from '../../lib/errors'
import { signInAs } from '../../mocks/handlers/auth'
import { seedCredential } from '../../mocks/handlers/connections'
import { llmDb, setConnectionModels } from '../../mocks/handlers/llm'
import { connectionModelsFor, uncataloguedModel } from '../../mocks/handlers/llm-catalog'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { renderWithProviders } from '../../test/render'
import { LLM_MODELS_STALE_MS, type LlmModel } from '../connections/connections-api'
import { formatModelDate } from './model-options'
import { ModelPicker } from './model-picker'

afterEach(() => {
  setTheme('light')
})

/** `YYYY-MM-DD`, `days` from today (UTC). */
const daysFromToday = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10)

const catalog = (): LlmModel[] => llmDb.catalogs.anthropic

/** A picker bound to form-like state, so typing and choosing change its value. */
function Harness({ connectionId, initial = '', emptyLabel }: { connectionId?: string; initial?: string; emptyLabel?: string }) {
  const [value, setValue] = useState(initial)
  return (
    <form aria-label="Harness">
      <ModelPicker
        id="model"
        label="Default model"
        catalog={catalog()}
        connectionId={connectionId}
        value={value}
        onChange={setValue}
        {...(emptyLabel === undefined ? {} : { emptyLabel })}
      />
      <output data-testid="value">{value}</output>
    </form>
  )
}

function ownCredential(provider: Parameters<typeof seedCredential>[0]['provider'] = 'anthropic') {
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  return seedCredential({ userId: me.id, provider, label: 'Work key', apiKey: 'sk-test-a1b2' })
}

async function openList(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: 'Show the Default model models' }))
  return screen.getByRole('listbox', { name: 'Default model models' })
}

const optionNames = (list: HTMLElement) => within(list).getAllByRole('option').map((o) => o.getAttribute('aria-label') ?? '')

describe('FR-603 the model picker', () => {
  it('FR603_openrouter_search: with an OpenRouter key, searching "glm" filters its list, and the choice is the model id', async () => {
    const key = ownCredential('openrouter')
    const user = userEvent.setup()
    renderWithProviders(<Harness connectionId={key.id} />)

    // OpenRouter has no catalog: the list is what its key can use, by id.
    await waitFor(() => {
      expect(screen.queryByText('Loading the models your key can use…')).not.toBeInTheDocument()
    })
    const list = await openList(user)
    expect(optionNames(list).map((n) => n.split(', ')[1])).toEqual([
      'anthropic/claude-opus-5-5',
      'google/gemini-4-carbon',
      'mistralai/mistral-large-4-0',
      'openai/gpt-6.2-sol',
      'z-ai/glm-5.1',
      'z-ai/glm-5.1-air',
    ])

    await user.type(screen.getByRole('combobox', { name: 'Default model' }), 'glm')
    expect(optionNames(screen.getByRole('listbox')).map((n) => n.split(', ')[1])).toEqual(['z-ai/glm-5.1', 'z-ai/glm-5.1-air'])
    // Nothing is highlighted until an arrow key: the first ArrowDown goes to the first match.
    await user.keyboard('{ArrowDown}{Enter}')
    expect(screen.getByTestId('value')).toHaveTextContent('z-ai/glm-5.1')
    expect(screen.getByTestId('value')).not.toHaveTextContent('air')
    expect(screen.getByRole('combobox', { name: 'Default model' })).toHaveAttribute('aria-expanded', 'false')
  })

  it('FR603_enter_keeps_a_typed_id: Enter without arrows keeps the typed id, even when a listed id contains it', async () => {
    const key = ownCredential('openrouter')
    const user = userEvent.setup()
    renderWithProviders(<Harness connectionId={key.id} />)
    await waitFor(() => {
      expect(llmDb.modelRequests.get(key.id)).toBe(1)
    })
    const input = screen.getByRole('combobox', { name: 'Default model' })
    await user.type(input, 'z-ai/glm-5')
    expect(within(screen.getByRole('listbox')).getAllByRole('option')).toHaveLength(2)
    await user.keyboard('{Enter}')
    expect(screen.getByTestId('value')).toHaveTextContent(/^z-ai\/glm-5$/)
    expect(input).toHaveAttribute('aria-expanded', 'false')

    // A typed id equal to a listed one picks it.
    await user.clear(input)
    await user.type(input, 'z-ai/glm-5.1-air')
    await user.keyboard('{Enter}')
    expect(screen.getByTestId('value')).toHaveTextContent(/^z-ai\/glm-5\.1-air$/)
  })

  it('FR603_scroll_into_view: the highlighted option is scrolled into view as the arrows move', async () => {
    const scroll = vi.spyOn(Element.prototype, 'scrollIntoView')
    try {
      const key = ownCredential('openrouter')
      const user = userEvent.setup()
      renderWithProviders(<Harness connectionId={key.id} />)
      await waitFor(() => {
        expect(screen.queryByText('Loading the models your key can use…')).not.toBeInTheDocument()
      })
      await user.click(screen.getByRole('combobox', { name: 'Default model' }))
      await user.keyboard('{ArrowDown}{ArrowDown}{ArrowDown}{ArrowDown}{ArrowDown}{ArrowDown}')
      const options = within(screen.getByRole('listbox')).getAllByRole('option')
      expect(screen.getByRole('combobox', { name: 'Default model' })).toHaveAttribute('aria-activedescendant', options[5]?.id)
      expect(scroll.mock.contexts.at(-1)).toBe(options[5])
      expect(scroll).toHaveBeenLastCalledWith({ block: 'nearest' })
    } finally {
      scroll.mockRestore()
    }
  })

  it('FR603_quiet_status: only a picker showing the list status reports a failed list; the others fall back quietly', async () => {
    const key = ownCredential()
    llmDb.modelsFailure.set(key.id, 'unavailable')
    renderWithProviders(
      <>
        <ModelPicker id="a" label="Default model" catalog={catalog()} connectionId={key.id} value="" onChange={() => undefined} />
        <ModelPicker id="b" label="Code generator" catalog={catalog()} connectionId={key.id} value="" onChange={() => undefined} showListStatus={false} />
        <ModelPicker id="c" label="Code review" catalog={catalog()} connectionId={key.id} value="" onChange={() => undefined} showListStatus={false} />
      </>,
    )
    expect(await screen.findByRole('alert')).toHaveTextContent(contextualErrorMessages.llmModels.LLM_PROVIDER_UNAVAILABLE)
    expect(screen.getAllByRole('alert')).toHaveLength(1)
    expect(screen.getAllByRole('button', { name: 'Try again' })).toHaveLength(1)
  })

  it('FR602_cost_unknown: a model with no price shows "Cost unknown", never $0; priced models show input, cached and output', async () => {
    const key = ownCredential('openrouter')
    const user = userEvent.setup()
    renderWithProviders(<Harness connectionId={key.id} initial="z-ai/glm-5.1-air" />)

    expect(await screen.findByTestId('model-summary')).toHaveTextContent('Z.AI: GLM 5.1 Air · 128K context · Cost unknown')
    const list = await openList(user)
    const air = within(list).getByRole('option', { name: /^Z\.AI: GLM 5\.1 Air/ })
    expect(air).toHaveTextContent('Cost unknown')
    expect(air).not.toHaveTextContent('$0')
    expect(within(list).getByRole('option', { name: /^Z\.AI: GLM 5\.1,/ })).toHaveTextContent(
      '200K context · $0.60 in · $0.11 cached · $2.20 out per million tokens',
    )
  })

  it('FR603_catalog_first: catalog models first (★ recommended), then the others by id; older ones aren’t offered', async () => {
    const key = ownCredential('openai')
    setConnectionModels(key.id, [
      uncataloguedModel('gpt-zeta'),
      ...connectionModelsFor('openai'),
      uncataloguedModel('gpt-alpha'),
    ])
    const user = userEvent.setup()
    renderWithProviders(<Harness connectionId={key.id} initial="gpt-6.2-sol" />)
    await screen.findByText(/GPT-6\.2 Sol ·/)

    const list = await openList(user)
    expect(optionNames(list).map((n) => n.split(', ')[0])).toEqual([
      'GPT-6.3 Astra',
      'GPT-6.2 Sol (recommended)',
      'gpt-6.2-sol-preview',
      'gpt-alpha',
      'gpt-zeta',
    ])
    expect(within(list).getByRole('option', { name: /^GPT-6\.2 Sol/ })).toHaveTextContent('Recommended')
  })

  it('FR603_retiring_badge: a model retiring in 20 days shows "Retires {date}" in the list and next to the chosen model', async () => {
    const key = ownCredential()
    const retiresOn = daysFromToday(20)
    setConnectionModels(key.id, [
      { ...uncataloguedModel('claude-opus-5-5'), name: 'Claude Opus 5.5', inCatalog: true, inPicker: true, retiresOn, retiringSoon: true },
      { ...uncataloguedModel('claude-haiku-4-5'), name: 'Claude Haiku 4.5', inCatalog: true, inPicker: false, retiresOn: daysFromToday(-3), retired: true },
      { ...uncataloguedModel('claude-opus-5'), name: 'Claude Opus 5', inCatalog: true, inPicker: false },
    ])
    const user = userEvent.setup()
    renderWithProviders(<Harness connectionId={key.id} initial="claude-opus-5-5" />)

    const badge = `Retires ${formatModelDate(retiresOn)}`
    const summary = await screen.findByTestId('model-summary')
    await waitFor(() => {
      expect(summary).toHaveTextContent(badge)
    })
    // The flag is part of the field's description, so a screen reader hears it.
    expect(screen.getByRole('combobox', { name: 'Default model' })).toHaveAccessibleDescription(expect.stringContaining(badge))
    const list = await openList(user)
    expect(within(list).getByRole('option', { name: /^Claude Opus 5\.5/ })).toHaveTextContent(badge)
    // Older models (inPicker false) aren't offered unless chosen.
    expect(optionNames(list).map((n) => n.split(', ')[0])).toEqual(['Claude Opus 5.5'])
  })

  it('FR603_retired_current_model_stays_shown: an older, retired model already chosen is listed with "Retired"', async () => {
    const key = ownCredential()
    setConnectionModels(key.id, [
      { ...uncataloguedModel('claude-opus-5-5'), name: 'Claude Opus 5.5', inCatalog: true, inPicker: true },
      { ...uncataloguedModel('claude-haiku-4-5'), name: 'Claude Haiku 4.5', inCatalog: true, inPicker: false, retiresOn: daysFromToday(-3), retired: true },
    ])
    const user = userEvent.setup()
    renderWithProviders(<Harness connectionId={key.id} initial="claude-haiku-4-5" />)

    await waitFor(() => {
      expect(screen.getByTestId('model-summary')).toHaveTextContent('Retired')
    })
    const list = await openList(user)
    expect(optionNames(list).map((n) => n.split(', ')[0])).toEqual(['Claude Opus 5.5', 'Claude Haiku 4.5'])
    expect(within(list).getByRole('option', { name: /^Claude Haiku 4\.5, Retired/ })).toHaveAttribute('aria-selected', 'true')
  })

  it.each([
    ['invalid', 'CREDENTIAL_INVALID'],
    ['unavailable', 'LLM_PROVIDER_UNAVAILABLE'],
  ] as const)('FR603_error_%s: the error copy is shown and the catalog is still offered', async (failure, code) => {
    const key = ownCredential()
    llmDb.modelsFailure.set(key.id, failure)
    const user = userEvent.setup()
    renderWithProviders(<Harness connectionId={key.id} initial="claude-opus-5-5" />)

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent(contextualErrorMessages.llmModels[code])
    expect(within(alert).getByRole('button', { name: 'Try again' })).toBeInTheDocument()
    const list = await openList(user)
    expect(optionNames(list).map((n) => n.split(', ')[0])).toEqual([
      'Claude Opus 5.5 (recommended)',
      'Claude Fable 5.2',
      'Claude Sonnet 5.5',
      'Claude Haiku 5.5',
    ])
  })

  it('FR603_cached_an_hour: a second picker for the same key reuses the list instead of asking again', async () => {
    const key = ownCredential()
    expect(LLM_MODELS_STALE_MS).toBe(60 * 60 * 1000)
    function Two() {
      const [second, setSecond] = useState(false)
      return (
        <>
          <Harness connectionId={key.id} />
          <button
            type="button"
            onClick={() => {
              setSecond(true)
            }}
          >
            Add another
          </button>
          {second && <ModelPicker id="second" label="Code generator" catalog={catalog()} connectionId={key.id} value="" onChange={() => undefined} />}
        </>
      )
    }
    const user = userEvent.setup()
    renderWithProviders(<Two />)
    await waitFor(() => {
      expect(llmDb.modelRequests.get(key.id)).toBe(1)
    })
    await waitFor(() => {
      expect(screen.queryByText('Loading the models your key can use…')).not.toBeInTheDocument()
    })
    await user.click(screen.getByRole('button', { name: 'Add another' }))
    expect(screen.getByRole('combobox', { name: 'Code generator' })).toBeInTheDocument()
    expect(llmDb.modelRequests.get(key.id)).toBe(1)
  })

  it('FR603_keyboard: arrows move through the list, Enter chooses, Escape closes; the empty option means the default', async () => {
    const user = userEvent.setup()
    signInAs({ email: 'ada@example.com' })
    renderWithProviders(<Harness emptyLabel="Use the default model" />)
    const input = screen.getByRole('combobox', { name: 'Default model' })

    await user.click(input)
    await user.keyboard('{ArrowDown}')
    expect(input).toHaveAttribute('aria-expanded', 'true')
    const list = screen.getByRole('listbox', { name: 'Default model models' })
    expect(input).toHaveAttribute('aria-activedescendant', within(list).getAllByRole('option')[0]?.id)
    await user.keyboard('{ArrowDown}{ArrowDown}{Enter}')
    expect(screen.getByTestId('value')).toHaveTextContent('claude-fable-5-2')
    await user.keyboard('{ArrowDown}{Escape}')
    expect(input).toHaveAttribute('aria-expanded', 'false')
  })

  it.each(THEMES.map((t) => [t]))('FR603_axe_%s: the picker, open, has no axe violations', async (theme) => {
    setTheme(theme)
    const key = ownCredential('openrouter')
    const user = userEvent.setup()
    const { container } = renderWithProviders(<Harness connectionId={key.id} initial="z-ai/glm-5.1" />)
    await screen.findByTestId('model-summary')
    await openList(user)
    expect(await axeViolations(container)).toEqual([])
  })
})
