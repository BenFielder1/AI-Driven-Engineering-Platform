import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { axeViolations, setTheme, THEMES } from '../../test/axe'
import { currentHref, renderRoute } from '../../test/render'
import { WIZARD_DRAFT_KEY } from '../projects/wizard-draft'

const settingsNav = () => screen.getByRole('navigation', { name: 'Settings' })

describe('FR-586: the Settings area', () => {
  it('FR586_index: /settings goes to /settings/profile', async () => {
    signInAs({ systemRole: 'user' })
    const { router } = await renderRoute('/settings')

    expect(await screen.findByRole('heading', { level: 1, name: 'Profile' })).toBeInTheDocument()
    await waitFor(() => {
      expect(currentHref(router)).toBe('/settings/profile')
    })
  })

  it.each([
    ['/connections?return=/build/new', '/settings/connections?return=%2Fbuild%2Fnew'],
    ['/account/connections?github=installed', '/settings/connections?github=installed'],
    ['/connections?gitlab=connected&tab=llm', '/settings/connections?gitlab=connected&tab=llm'],
    ['/account?from=email', '/settings/profile?from=email'],
  ])('FR586_redirect_keeps_query: %s redirects to %s', async (from, to) => {
    signInAs({ systemRole: 'user' })
    const { router } = await renderRoute(from)

    await waitFor(() => {
      expect(currentHref(router)).toBe(to)
    })
  })

  it.each([
    ['/connections?error=GIT_AUTH_FAILED&reason=a&reason=b#llm', '/settings/connections?error=GIT_AUTH_FAILED&reason=a&reason=b#llm'],
    ['/account/connections?b=2&a=1&b=3#source-control', '/settings/connections?b=2&a=1&b=3#source-control'],
    ['/account#email', '/settings/profile#email'],
    ['/settings?x=1&x=2#top', '/settings/profile?x=1&x=2#top'],
  ])('FR586_redirect_keeps_hash_and_repeated_keys: %s redirects to %s', async (from, to) => {
    signInAs({ systemRole: 'user' })
    const { router } = await renderRoute(from)

    await waitFor(() => {
      expect(currentHref(router)).toBe(to)
    })
  })

  it('FR586_wizard_return: the new project wizard’s way back to Connections still works through the old address', async () => {
    sessionStorage.setItem(WIZARD_DRAFT_KEY, JSON.stringify({ values: { name: 'Inventory tracker' }, step: 5 }))
    signInAs({ systemRole: 'user' })
    const { router } = await renderRoute('/connections?return=/build/new')

    expect(await screen.findByRole('link', { name: 'Back to the new project' })).toHaveAttribute('href', '/build/new')
    expect(router.state.location.pathname).toBe('/settings/connections')
  })

  it('FR586_section_nav: Account (Profile, Security, Appearance), then Notifications, Connections and API tokens; one aria-current="page"', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/settings/appearance')
    await screen.findByRole('heading', { level: 1, name: 'Appearance' })

    const nav = settingsNav()
    const account = within(nav).getByRole('list', { name: 'Account' })
    expect(within(account).getAllByRole('link').map((l) => [l.textContent, l.getAttribute('href')])).toEqual([
      ['Profile', '/settings/profile'],
      ['Security', '/settings/security'],
      ['Appearance', '/settings/appearance'],
    ])
    expect(within(nav).getAllByRole('link').slice(3).map((l) => [l.textContent, l.getAttribute('href')])).toEqual([
      ['Notifications', '/settings/notifications'],
      ['Connections', '/settings/connections'],
      ['API tokens', '/settings/tokens'],
    ])
    expect(within(nav).getByRole('link', { name: 'Appearance' })).toHaveAttribute('aria-current', 'true')
    expect(within(nav).getByRole('link', { name: 'Profile' })).not.toHaveAttribute('aria-current')
    // FR-584: exactly one link marks the page, the sidebar's.
    const current = document.querySelectorAll('a[aria-current="page"]')
    expect(current).toHaveLength(1)
    expect(within(screen.getByRole('navigation', { name: 'Main' })).getByRole('link', { name: 'Appearance' })).toBe(current[0])
    const crumbs = screen.getByRole('navigation', { name: 'Breadcrumb' })
    expect(within(crumbs).getByRole('link', { name: 'Settings' })).toHaveAttribute('href', '/settings/profile')
  })

  it('FR586_connections_left_workspace: Connections is in the sidebar’s Settings group, not Workspace', async () => {
    signInAs({ systemRole: 'user' })
    await renderRoute('/settings/connections')
    await screen.findByRole('heading', { level: 1, name: 'Connections' })

    const main = screen.getByRole('navigation', { name: 'Main' })
    expect(within(within(main).getByRole('list', { name: 'Workspace' })).queryByRole('link', { name: 'Connections' })).not.toBeInTheDocument()
    expect(within(within(main).getByRole('list', { name: 'Settings' })).getByRole('link', { name: 'Connections' })).toHaveAttribute(
      'aria-current',
      'page',
    )
  })

  for (const theme of THEMES) {
    it.each([
      ['/settings/profile', 'Profile'],
      ['/settings/security', 'Security'],
      ['/settings/appearance', 'Appearance'],
      ['/settings/notifications', 'Notifications'],
      ['/settings/connections', 'Connections'],
      ['/settings/tokens', 'API tokens'],
    ])(`FR586_axe_${theme}: %s has no axe violations in the ${theme} theme`, async (path, title) => {
      setTheme(theme)
      signInAs({ systemRole: 'user' })
      const { container } = await renderRoute(path)
      await screen.findByRole('heading', { level: 1, name: title })
      await waitFor(() => {
        expect(screen.queryAllByText(/^Loading\b/)).toHaveLength(0)
      })
      expect(await axeViolations(container)).toEqual([])
    })
  }
})
