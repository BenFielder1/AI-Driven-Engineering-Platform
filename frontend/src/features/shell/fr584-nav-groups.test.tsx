import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it } from 'vitest'

import { seedUser, signInAs } from '../../mocks/handlers/auth'
import { seedNotifications } from '../../mocks/handlers/notifications'
import { seedEngineProject, seedProject } from '../../mocks/handlers/projects'
import { renderRoute } from '../../test/render'
import { paletteEntries, workspaceSections, hrefFor } from './nav-config'
import { defaultGroupOpen, NAV_GROUPS_COOKIE, navGroupsCookieValue, parseNavGroups, serializeNavGroups } from './use-nav-groups'
import { SIDEBAR_STORAGE_KEY } from './use-sidebar-preference'

const sidebar = () => screen.getByRole('complementary', { name: 'Sidebar' })
const groupButton = (name: string) => within(sidebar()).getByRole('button', { name: new RegExp(`^${name}`) })
const section = (key: string): HTMLElement => {
  const element = sidebar().querySelector<HTMLElement>(`[data-section="${key}"]`)
  if (!element) {
    throw new Error(`No ${key} group`)
  }
  return element
}
const setCookie = (value: string) => {
  document.cookie = `${NAV_GROUPS_COOKIE}=${value}; Path=/`
}

beforeEach(() => {
  document.cookie = `${NAV_GROUPS_COOKIE}=; Max-Age=0; Path=/`
  // The groups have headings in the full-width sidebar; jsdom matches no media query, so pin it expanded.
  localStorage.setItem(SIDEBAR_STORAGE_KEY, 'expanded')
})

describe('FR-584: collapsible app navigation (§7.3)', () => {
  it('FR584_cookie: choices round-trip through the tevrin.nav cookie; unknown groups and values are ignored', () => {
    const value = serializeNavGroups({ admin: true, workspace: false })
    expect(parseNavGroups(value)).toEqual({ workspace: false, admin: true })
    expect(navGroupsCookieValue(`a=b; ${NAV_GROUPS_COOKIE}=${value}; c=d`)).toBe(value)
    expect(parseNavGroups(encodeURIComponent('admin:1,bogus:0,settings:x'))).toEqual({ admin: true })
    expect(parseNavGroups('%E0%A4%A')).toEqual({})
    expect(defaultGroupOpen('admin')).toBe(false)
    expect(defaultGroupOpen('workspace')).toBe(true)
    expect(defaultGroupOpen('settings')).toBe(true)
  })

  it('FR584_current_group_open: with Admin closed, /admin/users opens the Admin group on first paint and exactly one link is the current page', async () => {
    setCookie(serializeNavGroups({ admin: false }))
    signInAs({ systemRole: 'admin', name: 'Ada Admin' })
    await renderRoute('/admin/users')

    // The shell's first render: no effect has run yet that could open the group later.
    await screen.findByRole('complementary', { name: 'Sidebar' })
    expect(groupButton('Admin')).toHaveAttribute('aria-expanded', 'true')
    expect(section('admin')).toHaveAttribute('data-open', 'true')
    await screen.findByRole('heading', { level: 1, name: 'Admin' })
    const current = document.querySelectorAll('a[aria-current="page"]')
    expect(current).toHaveLength(1)
    expect(current[0]).toHaveTextContent('Users')
    expect(within(sidebar()).getByRole('list', { name: 'Admin' })).toContainElement(current[0] as HTMLElement)
  })

  it('FR584_one_current_engine_mode: on an engine project page only its nav item is aria-current="page" (not the Engine projects link)', async () => {
    const owner = seedUser({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
    const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedEngineProject({ name: 'Morning runs', packId: 'coach', members: [{ userId: me.id, role: 'owner' }, { userId: owner.id, role: 'viewer' }] })
    await renderRoute(`/engine/${project.id}/settings/general`)
    await screen.findByRole('navigation', { name: 'Settings sections' })

    expect(within(sidebar()).getByRole('link', { name: /^Engine projects/ })).not.toHaveAttribute('aria-current')
    const current = document.querySelectorAll('a[aria-current="page"]')
    expect(current).toHaveLength(1)
    expect(current[0]).toHaveTextContent('Settings')
    expect(sidebar()).toContainElement(current[0] as HTMLElement)
  })

  it('FR584_one_current_build_mode: on a build project stage page only the sidebar item is aria-current="page"', async () => {
    signInAs({ email: 'ada@example.com', systemRole: 'user' })
    const project = seedProject({ currentPhase: 'execution' })
    await renderRoute(`/build/${project.id}/review`)
    await screen.findByRole('navigation', { name: 'Lifecycle stages' }, { timeout: 5000 })

    const current = document.querySelectorAll('a[aria-current="page"]')
    expect(current).toHaveLength(1)
    expect(current[0]).toHaveTextContent('Review')
    expect(sidebar()).toContainElement(current[0] as HTMLElement)
  })

  it('FR584_disclosure: headings are buttons with aria-expanded (no menu roles); groups start open except Admin', async () => {
    signInAs({ systemRole: 'admin', name: 'Ada Admin' })
    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })

    expect(within(sidebar()).queryByRole('menu')).not.toBeInTheDocument()
    expect(within(sidebar()).queryByRole('menuitem')).not.toBeInTheDocument()
    expect(groupButton('Workspace')).toHaveAttribute('aria-expanded', 'true')
    expect(groupButton('Settings')).toHaveAttribute('aria-expanded', 'true')
    expect(groupButton('Admin')).toHaveAttribute('aria-expanded', 'false')
    // A closed group's links are inert: out of the Tab order and the accessibility tree.
    const adminLinks = within(section('admin')).getAllByRole('link', { hidden: true })
    expect(adminLinks.length).toBe(6)
    for (const link of adminLinks) {
      expect(link.closest('[inert]')).not.toBeNull()
    }
    expect(within(section('workspace')).getByRole('link', { name: 'Build projects' }).closest('[inert]')).toBeNull()
    expect(document.querySelectorAll('a[aria-current="page"]')).toHaveLength(1)
  })

  it('FR584_remembered: a choice is kept in the cookie and drawn on the next load; the group with the current page can still be closed', async () => {
    signInAs({ systemRole: 'admin', name: 'Ada Admin' })
    const first = await renderRoute('/admin/users')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: 'Admin' })

    await user.click(groupButton('Settings'))
    expect(groupButton('Settings')).toHaveAttribute('aria-expanded', 'false')
    // The current page's group opened by itself; the user can close it.
    await user.click(groupButton('Admin'))
    expect(groupButton('Admin')).toHaveAttribute('aria-expanded', 'false')
    expect(parseNavGroups(navGroupsCookieValue(document.cookie))).toEqual({ settings: false, admin: false })
    first.unmount()

    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })
    expect(groupButton('Settings')).toHaveAttribute('aria-expanded', 'false')
    expect(groupButton('Admin')).toHaveAttribute('aria-expanded', 'false')
    expect(groupButton('Workspace')).toHaveAttribute('aria-expanded', 'true')
  })

  it('FR584_badges: a closed group shows the sum of its badges', async () => {
    signInAs({ systemRole: 'admin', name: 'Ada Admin' })
    seedNotifications(3)
    await renderRoute('/admin')
    const user = userEvent.setup()
    await screen.findByRole('heading', { level: 1, name: 'Admin' })
    const workspace = section('workspace')
    const unread = Number((await within(workspace).findByTestId('nav-unread-badge')).textContent)
    const gates = Number(within(workspace).queryByTestId('nav-gates-badge')?.textContent ?? '0')
    expect(unread + gates).toBeGreaterThan(0)

    await user.click(groupButton('Workspace'))
    expect(within(workspace).getByTestId('nav-group-badge')).toHaveTextContent(String(unread + gates))
    expect(groupButton('Workspace')).toHaveAccessibleName(`Workspace, ${String(unread + gates)} to look at`)
    // The list keeps its plain name.
    expect(within(sidebar()).getByRole('list', { name: 'Workspace', hidden: true })).toBeInTheDocument()
  })

  it('FR584_rail: in the icon rail the groups show dividers, not headings, and every item stays reachable', async () => {
    localStorage.removeItem(SIDEBAR_STORAGE_KEY)
    setCookie(serializeNavGroups({ workspace: false }))
    signInAs({ systemRole: 'admin', name: 'Ada Admin' })
    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })

    expect(within(sidebar()).queryByRole('button', { name: /^Workspace/ })).not.toBeInTheDocument()
    expect(within(sidebar()).getAllByTestId('nav-group-divider')).toHaveLength(2)
    expect(within(sidebar()).getByRole('link', { name: 'Build projects' }).closest('[inert]')).toBeNull()
    expect(within(sidebar()).getByRole('link', { name: 'Users' }).closest('[inert]')).toBeNull()
  })

  it('FR584_motion: open and close animate for at most 200 ms, and not with reduced motion', async () => {
    signInAs()
    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })
    const region = section('workspace').querySelector('.grid')
    expect(region?.className).toMatch(/\bduration-200\b/)
    expect(region?.className).toMatch(/\bmotion-reduce:transition-none\b/)
  })

  it('FR584_palette: the command palette still reaches every page in the sidebar groups', () => {
    for (const viewer of [{ isAdmin: false }, { isAdmin: true }]) {
      const hrefs = new Set(paletteEntries(viewer).map((e) => e.href))
      for (const item of workspaceSections(viewer).flatMap((s) => s.items)) {
        // Home is reached through the "Go to Home" action (FR-209).
        if (item.key !== 'home') {
          expect(hrefs, item.key).toContain(hrefFor(item))
        }
      }
    }
  })
})
