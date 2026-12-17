import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { formatDateTime, setDisplayTimeZone } from '../../lib/format'
import { THEME_STORAGE_KEY } from '../../lib/theme'
import { browserTimeZone, TIMELINE_VERBOSITY_STORAGE_KEY } from '../../lib/user-preferences'
import { authDb, signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { renderRoute } from '../../test/render'
import { preferencesKeys } from './settings-api'

async function openAppearance() {
  const utils = await renderRoute('/settings/appearance')
  await screen.findByRole('heading', { level: 1, name: 'Appearance' })
  const theme = await screen.findByRole('group', { name: 'Theme' })
  return { ...utils, theme, user: userEvent.setup() }
}

describe('FR-590: Settings → Appearance and preferences', () => {
  it('FR590_follows_the_user: dark saved in one browser opens dark in another, and the user menu has no theme control', async () => {
    const me = signInAs({ systemRole: 'user', name: 'Ada' })
    authDb.preferences.set(me.id, { theme: 'dark', timelineVerbosity: 'summary', timeZone: 'Asia/Tokyo' })
    // This browser has never chosen anything (or chose light): the account's value wins once it loads.
    localStorage.setItem(THEME_STORAGE_KEY, 'light')
    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })

    await waitFor(() => {
      expect(document.documentElement).toHaveClass('dark')
    })
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark')
    expect(localStorage.getItem(TIMELINE_VERBOSITY_STORAGE_KEY)).toBe('summary')

    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: 'Account menu for Ada' }))
    const menu = await screen.findByRole('menu')
    expect(within(menu).queryByRole('menuitemradio')).not.toBeInTheDocument()
    expect(within(menu).queryByText('Theme')).not.toBeInTheDocument()
    setDisplayTimeZone(null)
  })

  it('FR590_theme_saved: choosing a theme applies it at once and saves all three preferences', async () => {
    const me = signInAs({ systemRole: 'user' })
    const { theme, user } = await openAppearance()
    expect(within(theme).getByRole('radio', { name: 'System' })).toBeChecked()

    await user.click(within(theme).getByRole('radio', { name: 'Dark' }))

    expect(document.documentElement).toHaveClass('dark')
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark')
    expect(await screen.findByText('Theme saved. It follows you to other browsers.')).toBeInTheDocument()
    expect(authDb.preferences.get(me.id)).toMatchObject({ theme: 'dark', timelineVerbosity: 'detailed', timeZone: null })
    expect(authDb.preferenceWrites).toEqual([{ theme: 'dark', timelineVerbosity: 'detailed', timeZone: null }])
  })

  it('FR590_verbosity_and_time_zone: the run timeline’s verbosity and the time zone are saved too', async () => {
    const me = signInAs({ systemRole: 'user' })
    const { user } = await openAppearance()

    await user.click(within(screen.getByRole('group', { name: 'Run timeline' })).getByRole('radio', { name: /Summary/ }))
    expect(localStorage.getItem(TIMELINE_VERBOSITY_STORAGE_KEY)).toBe('summary')
    await waitFor(() => {
      expect(authDb.preferences.get(me.id)?.timelineVerbosity).toBe('summary')
    })

    const zone = screen.getByLabelText('Time zone')
    expect(within(zone).getAllByRole('option')[0]).toHaveTextContent(`This browser's time zone (${browserTimeZone()})`)
    await user.selectOptions(zone, 'Asia/Tokyo')
    await waitFor(() => {
      expect(authDb.preferences.get(me.id)).toMatchObject({ theme: 'system', timelineVerbosity: 'summary', timeZone: 'Asia/Tokyo' })
    })

    await user.selectOptions(zone, '')
    await waitFor(() => {
      expect(authDb.preferences.get(me.id)?.timeZone).toBeNull()
    })
  })

  it('FR590_save_failed: a failed save says the choice applies in this browser only', async () => {
    signInAs({ systemRole: 'user' })
    server.use(http.put('*/api/me/preferences', () => problem(400, 'VALIDATION', 'One or more preferences are invalid.')))
    const { theme, user } = await openAppearance()

    await user.click(within(theme).getByRole('radio', { name: 'Light' }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/Theme applies in this browser only/)
    expect(within(theme).getByRole('radio', { name: 'Light' })).toBeChecked()
  })

  it('FR590_palette_theme_saved: the ⌘K theme commands stay, and their choice is saved to the account', async () => {
    const me = signInAs({ systemRole: 'user' })
    const { queryClient } = await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })
    // A choice is saved once the account's preferences have loaded (before that it stays in this browser).
    await waitFor(() => {
      expect(queryClient.getQueryData(preferencesKeys.all)).toBeDefined()
    })
    const user = userEvent.setup()

    const [search] = screen.getAllByRole('button', { name: 'Search pages' })
    if (!search) {
      throw new Error('no search button')
    }
    await user.click(search)
    const dialog = await screen.findByRole('dialog', { name: 'Command palette' })
    await user.click(await within(dialog).findByRole('option', { name: 'Switch theme: Dark' }))

    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark')
    await waitFor(() => {
      expect(authDb.preferences.get(me.id)?.theme).toBe('dark')
    })
  })

  it('FR590_time_zone_formatting: formatDateTime shows times in the chosen zone', () => {
    const iso = '2026-12-17T12:00:00Z'
    setDisplayTimeZone('UTC')
    const utc = formatDateTime(iso)
    setDisplayTimeZone('Asia/Tokyo')
    const tokyo = formatDateTime(iso)
    setDisplayTimeZone('Not/AZone')
    expect(formatDateTime(iso)).toMatch(/\d/)
    setDisplayTimeZone(null)
    expect(tokyo).not.toBe(utc)
  })
})
