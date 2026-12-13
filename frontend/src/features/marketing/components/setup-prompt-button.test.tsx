import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'

import { renderRoute } from '../../../test/render'
import { setupPrompt } from '../content/setup-prompt'

describe('FR-563 Copy setup prompt on /product/developers', () => {
  it('FR563_developers_page: the button copies the prompt and says "Copied" in a polite live region', async () => {
    const user = userEvent.setup()
    await renderRoute('/product/developers')
    await screen.findByRole('heading', { level: 1 })
    const writeText = vi.fn(() => Promise.resolve())
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    const section = within(screen.getByTestId('setup-prompt'))

    await user.click(section.getByRole('button', { name: 'Copy setup prompt' }))

    expect(writeText).toHaveBeenCalledWith(setupPrompt)
    expect(await section.findByRole('status')).toHaveTextContent('Copied')
    expect(section.getByRole('status')).toHaveAttribute('aria-live', 'polite')
  })

  it('FR563_failed_copy: when the clipboard refuses, the live region says so', async () => {
    const user = userEvent.setup()
    await renderRoute('/product/developers')
    await screen.findByRole('heading', { level: 1 })
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: () => Promise.reject(new Error('denied')) }, configurable: true })
    const section = within(screen.getByTestId('setup-prompt'))

    await user.click(section.getByRole('button', { name: 'Copy setup prompt' }))

    expect(await section.findByText(/Couldn’t copy/)).toBeInTheDocument()
  })
})
