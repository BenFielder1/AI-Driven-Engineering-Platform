import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { authDb, PASSWORD_URL, signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { renderRoute } from '../../test/render'
import { displayNameSchema } from './profile-name-form'

const sidebar = () => screen.getByRole('complementary', { name: 'Sidebar' })

async function openProfile() {
  const utils = await renderRoute('/settings/profile')
  await screen.findByRole('heading', { level: 1, name: 'Profile' })
  const name = await screen.findByLabelText('Display name')
  return { ...utils, name, user: userEvent.setup() }
}

describe('FR-587: Settings → Profile', () => {
  it('FR587_name_rules: the client mirrors the server: trimmed, 1–80 characters, no control characters', () => {
    expect(displayNameSchema.safeParse('  Ada Lovelace  ')).toEqual({ success: true, data: 'Ada Lovelace' })
    expect(displayNameSchema.safeParse('a'.repeat(80)).success).toBe(true)
    expect(displayNameSchema.safeParse('a'.repeat(81)).success).toBe(false)
    expect(displayNameSchema.safeParse('   ').success).toBe(false)
    expect(displayNameSchema.safeParse('Ada\u0007').success).toBe(false)
    expect(displayNameSchema.safeParse('Ada Lovelace').success).toBe(false)
    // Code points, as the server counts: 80 emoji is fine.
    expect(displayNameSchema.safeParse('😀'.repeat(80)).success).toBe(true)
  })

  it('FR587_name_too_long: 81 characters or only spaces are refused before any request', async () => {
    signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
    const { name, user } = await openProfile()

    await user.clear(name)
    await user.click(name)
    await user.paste('a'.repeat(81))
    await user.click(screen.getByRole('button', { name: 'Save name' }))
    expect(await screen.findByText('Your name can be at most 80 characters.')).toBeInTheDocument()
    expect(name).toHaveAttribute('aria-invalid', 'true')

    await user.clear(name)
    await user.paste('   ')
    await user.click(screen.getByRole('button', { name: 'Save name' }))
    expect(await screen.findByText('Enter your name.')).toBeInTheDocument()
    expect(authDb.users[0]?.name).toBe('Ada Lovelace')
  })

  it('FR587_name_saved: a new name is trimmed, saved and shown in the sidebar', async () => {
    signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
    const { name, user } = await openProfile()

    await user.clear(name)
    await user.paste('  Ada King  ')
    await user.click(screen.getByRole('button', { name: 'Save name' }))

    expect(await screen.findByText('Name saved.')).toBeInTheDocument()
    expect(authDb.users[0]?.name).toBe('Ada King')
    await waitFor(() => {
      expect(within(sidebar()).getByRole('button', { name: 'Account menu for Ada King' })).toBeInTheDocument()
    })
  })

  it('FR587_server_error: a 400 VALIDATION on name shows on the field', async () => {
    signInAs({ name: 'Ada Lovelace', systemRole: 'user' })
    server.use(
      http.patch('*/api/auth/me', () =>
        problem(400, 'VALIDATION', "Your name can't contain control characters.", { errors: { name: ["Your name can't contain control characters."] } }),
      ),
    )
    const { name, user } = await openProfile()

    await user.clear(name)
    await user.paste('Ada')
    await user.click(screen.getByRole('button', { name: 'Save name' }))

    expect(await screen.findByText("Your name can't contain control characters.")).toBeInTheDocument()
    expect(name).toHaveAttribute('aria-invalid', 'true')
  })

  it('FR587_email_read_only: the email shows with its verification state, and can’t be edited; commit credit is here', async () => {
    signInAs({ email: 'ada@example.com', emailVerified: false, systemRole: 'user' })
    await openProfile()

    const email = screen.getByRole('region', { name: 'Email' })
    expect(within(email).getByText('ada@example.com')).toBeInTheDocument()
    expect(within(email).getByText('Not verified')).toBeInTheDocument()
    expect(email.querySelector('input, textarea')).toBeNull()
    expect([...document.querySelectorAll('input')].some((i) => i.value === 'ada@example.com')).toBe(false)
    expect(screen.getByRole('checkbox', { name: 'Credit me on commits made by Tevrin' })).toBeChecked()
  })
})

describe('FR-588: Settings → Security', () => {
  async function openSecurity() {
    await renderRoute('/settings/security')
    await screen.findByRole('heading', { level: 1, name: 'Security' })
    return screen.getByRole('region', { name: 'Password' })
  }

  it('FR588_change_password: with a password, links to the auth host’s Change password page with one line of explanation', async () => {
    signInAs({ hasPassword: true, systemRole: 'user' })
    const section = await openSecurity()

    const link = await within(section).findByRole('link', { name: 'Change password' })
    expect(link).toHaveAttribute('href', PASSWORD_URL)
    expect(link).not.toHaveAttribute('target')
    expect(link).toHaveAccessibleDescription(/Opens the Tevrin sign-in service\. .*signs you out everywhere else\./)
    // No password reaches the web domain: there is no password field here.
    expect(document.querySelector('input[type="password"]')).toBeNull()
  })

  it('FR588_set_password: a Git-host-only account is offered "Set a password"', async () => {
    signInAs({ hasPassword: false, systemRole: 'user' })
    const section = await openSecurity()

    expect(await within(section).findByRole('link', { name: 'Set a password' })).toHaveAttribute('href', PASSWORD_URL)
    expect(within(section).queryByRole('link', { name: 'Change password' })).not.toBeInTheDocument()
  })

  it('FR588_no_password_url: without a passwordUrl, it says passwords can’t be changed here', async () => {
    authDb.passwordUrl = null
    signInAs({ systemRole: 'user' })
    const section = await openSecurity()

    expect(await within(section).findByTestId('password-unavailable')).toBeInTheDocument()
    expect(within(section).queryByRole('link')).not.toBeInTheDocument()
  })

  it('FR-2: offers "Link GitHub" when GitHub is enabled and not yet linked, coming back to Security', async () => {
    authDb.githubMode = 'oauth'
    signInAs({ githubLinked: false, systemRole: 'user' })
    await openSecurity()

    expect(await screen.findByRole('link', { name: 'Link GitHub' })).toHaveAttribute(
      'href',
      '/api/auth/github/link?returnUrl=%2Fsettings%2Fsecurity',
    )
  })

  it('FR-2: shows the linked state instead of the link button', async () => {
    authDb.githubMode = 'oauth'
    signInAs({ githubLinked: true, systemRole: 'user' })
    await openSecurity()
    expect(await screen.findByText(/Your GitHub account is linked/)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Link GitHub' })).not.toBeInTheDocument()
  })

  it('FR-2: hides "Link GitHub" when GitHub is not configured', async () => {
    authDb.githubMode = 'none'
    signInAs({ systemRole: 'user' })
    await openSecurity()
    expect(await screen.findByText(/GitHub sign-in isn't configured/)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Link GitHub' })).not.toBeInTheDocument()
  })
})
