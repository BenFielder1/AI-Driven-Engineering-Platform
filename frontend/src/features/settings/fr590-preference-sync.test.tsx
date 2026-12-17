import { QueryClient } from '@tanstack/react-query'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { DateTime } from '../../components/shared/date-time'
import { formatDateTime } from '../../lib/format'
import { readThemePreference, setThemePreference, THEME_STORAGE_KEY } from '../../lib/theme'
import {
  readDisplayTimeZone,
  TIMELINE_VERBOSITY_STORAGE_KEY,
  readTimelineVerbosity,
  setDisplayTimeZone,
  setTimelineVerbosity,
  TIME_ZONE_STORAGE_KEY,
} from '../../lib/user-preferences'
import { authDb, DEFAULT_PREFERENCES, signInAs } from '../../mocks/handlers/auth'
import { server } from '../../mocks/server'
import { renderRoute } from '../../test/render'
import { preferencesKeys, savePreferences, type UserPreferences } from './settings-api'

type Preferences = Schemas['UserPreferencesDto']

function deferred<T>() {
  let resolve: (value: T) => void = () => undefined
  const promise = new Promise<T>((r) => {
    resolve = r
  })
  return { promise, resolve }
}

const ISO = '2026-12-17T12:00:00Z'
const SAVED_AT = '2026-12-01T09:00:00Z'

describe('FR-590: the time zone, sign-out and saving preferences', () => {
  it('FR590_time_zone_rerenders: a date already on screen follows a change of zone, and the zone is cached in this browser', () => {
    render(<DateTime iso={ISO} />)
    act(() => {
      setDisplayTimeZone('UTC')
    })
    expect(screen.getByText(formatDateTime(ISO, 'UTC'))).toBeInTheDocument()
    expect(localStorage.getItem(TIME_ZONE_STORAGE_KEY)).toBe('UTC')

    act(() => {
      setDisplayTimeZone('Asia/Tokyo')
    })
    expect(screen.getByText(formatDateTime(ISO, 'Asia/Tokyo'))).toBeInTheDocument()
    expect(formatDateTime(ISO, 'Asia/Tokyo')).not.toBe(formatDateTime(ISO, 'UTC'))

    act(() => {
      setDisplayTimeZone(null)
    })
    expect(localStorage.getItem(TIME_ZONE_STORAGE_KEY)).toBeNull()
    expect(readDisplayTimeZone()).toBeNull()
  })

  it('FR590_time_zone_cached_until_loaded: the cached zone applies at once, then the account’s value wins', async () => {
    const me = signInAs({ systemRole: 'user' })
    authDb.preferences.set(me.id, { theme: 'system', timelineVerbosity: 'detailed', timeZone: 'America/New_York' })
    localStorage.setItem(TIME_ZONE_STORAGE_KEY, 'Asia/Tokyo')
    expect(readDisplayTimeZone()).toBe('Asia/Tokyo')

    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })

    await waitFor(() => {
      expect(readDisplayTimeZone()).toBe('America/New_York')
    })
    expect(localStorage.getItem(TIME_ZONE_STORAGE_KEY)).toBe('America/New_York')
  })

  it('FR590_sign_out_resets: signing out resets the cached time zone and timeline verbosity, and keeps the theme', async () => {
    const me = signInAs({ systemRole: 'user', name: 'Ada' })
    authDb.preferences.set(me.id, { theme: 'dark', timelineVerbosity: 'summary', timeZone: 'Asia/Tokyo' })
    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })
    await waitFor(() => {
      expect(readDisplayTimeZone()).toBe('Asia/Tokyo')
    })
    expect(readTimelineVerbosity()).toBe('summary')

    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: 'Account menu for Ada' }))
    await user.click(within(await screen.findByRole('menu')).getByRole('menuitem', { name: /Sign out/ }))

    await waitFor(() => {
      expect(authDb.currentUserId).toBeNull()
    })
    await waitFor(() => {
      expect(readDisplayTimeZone()).toBeNull()
    })
    expect(readTimelineVerbosity()).toBe('detailed')
    expect(localStorage.getItem(THEME_STORAGE_KEY)).toBe('dark')
  })

  it('FR590_choice_before_load_kept: a ⌘K theme choice made before the preferences load isn’t undone by them, and is saved', async () => {
    const me = signInAs({ systemRole: 'user' })
    authDb.preferences.set(me.id, { theme: 'light', timelineVerbosity: 'summary', timeZone: null })
    const loaded = deferred<undefined>()
    server.use(
      http.get('*/api/me/preferences', async () => {
        await loaded.promise
        return HttpResponse.json<Preferences>({ theme: 'light', timelineVerbosity: 'summary', timeZone: null, updatedAt: SAVED_AT })
      }),
    )
    const { queryClient } = await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })

    // What the ⌘K "Switch theme" and the run timeline's toggle do (they announce the choice).
    act(() => {
      setThemePreference('dark')
    })
    loaded.resolve(undefined)
    await waitFor(() => {
      expect(queryClient.getQueryData(preferencesKeys.all)).toBeDefined()
    })

    await waitFor(() => {
      expect(authDb.preferences.get(me.id)).toMatchObject({ theme: 'dark', timelineVerbosity: 'summary', timeZone: null })
    })
    expect(readThemePreference()).toBe('dark')
    expect(document.documentElement).toHaveClass('dark')
    // The account's other values still apply.
    expect(readTimelineVerbosity()).toBe('summary')
    expect(authDb.preferenceWrites).toEqual([{ theme: 'dark', timelineVerbosity: 'summary', timeZone: null }])
  })

  it('FR590_choice_after_load_saved: a timeline toggle after load is saved, and the server’s value doesn’t bring the old one back', async () => {
    const me = signInAs({ systemRole: 'user' })
    const { queryClient } = await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })
    await waitFor(() => {
      expect(queryClient.getQueryData(preferencesKeys.all)).toBeDefined()
    })

    act(() => {
      setTimelineVerbosity('summary')
    })

    await waitFor(() => {
      expect(authDb.preferences.get(me.id)?.timelineVerbosity).toBe('summary')
    })
    expect(readTimelineVerbosity()).toBe('summary')
  })

  it('FR590_latest_save_wins: saves run one at a time, a superseded one isn’t sent and a stale answer is ignored', async () => {
    signInAs({ systemRole: 'user' })
    const queryClient = new QueryClient()
    const start: UserPreferences = { theme: 'system', timelineVerbosity: 'detailed', timeZone: null, updatedAt: SAVED_AT }
    queryClient.setQueryData(preferencesKeys.all, start)
    const sent: Preferences[] = []
    const answers: ((body: Preferences) => void)[] = []
    server.use(
      http.put('*/api/me/preferences', async ({ request }) => {
        const body = (await request.json()) as Preferences
        sent.push(body)
        const answer = deferred<Preferences>()
        answers.push(answer.resolve)
        return HttpResponse.json<Preferences>(await answer.promise)
      }),
    )

    // Two changes in the same moment: only the latest is sent, carrying both.
    const first = savePreferences(queryClient, { theme: 'dark' })
    const second = savePreferences(queryClient, { timelineVerbosity: 'summary' })
    await waitFor(() => {
      expect(sent).toHaveLength(1)
    })
    expect(sent[0]).toEqual({ theme: 'dark', timelineVerbosity: 'summary', timeZone: null })
    expect(await first).toBeNull()

    // A third change while the second is in flight: the second's answer arrives after it and is ignored.
    const third = savePreferences(queryClient, { theme: 'light' })
    answers[0]?.({ theme: 'dark', timelineVerbosity: 'summary', timeZone: null, updatedAt: SAVED_AT })
    expect(await second).toBeNull()
    await waitFor(() => {
      expect(sent).toHaveLength(2)
    })
    expect(sent[1]).toEqual({ theme: 'light', timelineVerbosity: 'summary', timeZone: null })
    answers[1]?.({ theme: 'light', timelineVerbosity: 'summary', timeZone: null, updatedAt: SAVED_AT })
    expect(await third).toEqual({ theme: 'light', timelineVerbosity: 'summary', timeZone: null, updatedAt: SAVED_AT })
    expect(queryClient.getQueryData(preferencesKeys.all)).toEqual({ theme: 'light', timelineVerbosity: 'summary', timeZone: null, updatedAt: SAVED_AT })
  })

  it('FR590_first_load_keeps_local_choice: an account that never saved preferences adopts this browser’s cached ones, once', async () => {
    const me = signInAs({ systemRole: 'user' })
    // A browser from before 1.1.0: dark theme, summary timeline and a zone cached locally; the account has none saved.
    localStorage.setItem(THEME_STORAGE_KEY, 'dark')
    localStorage.setItem(TIMELINE_VERBOSITY_STORAGE_KEY, 'summary')
    localStorage.setItem(TIME_ZONE_STORAGE_KEY, 'Asia/Tokyo')
    expect(authDb.preferences.get(me.id)).toBeUndefined()

    const { queryClient } = await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })

    await waitFor(() => {
      expect(authDb.preferences.get(me.id)).toMatchObject({ theme: 'dark', timelineVerbosity: 'summary', timeZone: 'Asia/Tokyo' })
    })
    expect(authDb.preferenceWrites).toEqual([{ theme: 'dark', timelineVerbosity: 'summary', timeZone: 'Asia/Tokyo' }])
    expect(document.documentElement).toHaveClass('dark')
    expect(readTimelineVerbosity()).toBe('summary')
    expect(readDisplayTimeZone()).toBe('Asia/Tokyo')
    await waitFor(() => {
      expect(queryClient.getQueryData<UserPreferences>(preferencesKeys.all)?.updatedAt).not.toBeNull()
    })
    expect(authDb.preferenceWrites).toHaveLength(1)
  })

  it('FR590_first_load_defaults_not_written: with nothing cached and nothing saved, no save is made', async () => {
    const me = signInAs({ systemRole: 'user' })
    const { queryClient } = await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })
    await waitFor(() => {
      expect(queryClient.getQueryData(preferencesKeys.all)).toEqual(DEFAULT_PREFERENCES)
    })

    expect(authDb.preferenceWrites).toEqual([])
    expect(authDb.preferences.get(me.id)).toBeUndefined()
  })

  it('FR590_saved_preferences_win: once the account has saved preferences, they win over this browser’s cache', async () => {
    const me = signInAs({ systemRole: 'user' })
    authDb.preferences.set(me.id, { theme: 'light', timelineVerbosity: 'detailed', timeZone: null, updatedAt: SAVED_AT })
    localStorage.setItem(THEME_STORAGE_KEY, 'dark')
    localStorage.setItem(TIME_ZONE_STORAGE_KEY, 'Asia/Tokyo')
    await renderRoute('/build')
    await screen.findByRole('heading', { level: 1, name: 'Build projects' })

    await waitFor(() => {
      expect(readThemePreference()).toBe('light')
    })
    await waitFor(() => {
      expect(readDisplayTimeZone()).toBeNull()
    })
    expect(authDb.preferenceWrites).toEqual([])
  })
})
