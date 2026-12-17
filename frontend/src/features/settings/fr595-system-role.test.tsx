import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { seedProject } from '../../mocks/handlers/projects'
import { renderRoute } from '../../test/render'

const pagesAUserCanOpen = [
  ['/home', /./],
  ['/build', 'Build projects'],
  ['/engine', 'Engine projects'],
  ['/settings/profile', 'Profile'],
  ['/settings/security', 'Security'],
  ['/settings/appearance', 'Appearance'],
  ['/settings/connections', 'Connections'],
  ['/settings/tokens', 'API tokens'],
] as const

describe('FR-595: only an admin sees a system role', () => {
  it.each(pagesAUserCanOpen)('FR595_hidden: for a user, %s shows no "Role: User" or "System role", nor in the user menu', async (path, title) => {
    signInAs({ systemRole: 'user', name: 'Bob' })
    seedProject({ name: 'Inventory tracker' })
    await renderRoute(path)
    await screen.findByRole('heading', { level: 1, name: title })
    await waitFor(() => {
      expect(screen.queryAllByText(/^Loading\b/)).toHaveLength(0)
    })

    await userEvent.setup().click(screen.getByRole('button', { name: 'Account menu for Bob' }))
    await screen.findByRole('menu')
    const text = document.body.textContent
    expect(text).not.toContain('Role: User')
    expect(text).not.toContain('System role')
    expect(text).not.toContain('Admin (not a member)')
  })

  it('FR595_admin_profile: an admin sees their system role on their own profile, but not in the user menu', async () => {
    signInAs({ systemRole: 'admin', name: 'Ada' })
    await renderRoute('/settings/profile')
    await screen.findByRole('heading', { level: 1, name: 'Profile' })

    expect(within(screen.getByRole('region', { name: 'System role' })).getByText(/^Admin\./)).toBeInTheDocument()
    await userEvent.setup().click(screen.getByRole('button', { name: 'Account menu for Ada' }))
    expect(within(await screen.findByRole('menu')).queryByText(/Role:/)).not.toBeInTheDocument()
  })
})
