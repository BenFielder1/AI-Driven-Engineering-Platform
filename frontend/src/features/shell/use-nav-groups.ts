import { createContext, use, useCallback, useState } from 'react'

import type { NavSection } from './nav-config'

/**
 * FR-584, SPEC §7.3: which sidebar groups are open. Groups start open except Admin. A choice is kept in the
 * `tevrin.nav` cookie (per browser, a year, `SameSite=Lax`), so the request carries it and the shell draws the right
 * state on its first paint: the shell only renders on the client once `me` has loaded (the `(app)` layout), and its first
 * render reads the cookie synchronously, so there is no frame with the default state. The group holding the current page
 * opens whatever the cookie says, and the user can still close it (until they go to another page).
 */
export type NavGroupKey = NavSection['key']

export const NAV_GROUPS_COOKIE = 'tevrin.nav'
const ONE_YEAR = 60 * 60 * 24 * 365
const GROUP_KEYS: readonly NavGroupKey[] = ['workspace', 'lifecycle', 'project', 'engine-project', 'pack-builder', 'settings', 'admin']

/** The open state of a group nobody has chosen for: open, except Admin. */
export const defaultGroupOpen = (key: NavGroupKey): boolean => key !== 'admin'

export type NavGroupChoices = Partial<Record<NavGroupKey, boolean>>

const isGroupKey = (value: string): value is NavGroupKey => (GROUP_KEYS as readonly string[]).includes(value)

/** `admin:1,workspace:0` (URI-encoded in the cookie) → `{ admin: true, workspace: false }`; anything else is ignored. */
export function parseNavGroups(value: string | undefined): NavGroupChoices {
  const choices: NavGroupChoices = {}
  if (!value) {
    return choices
  }
  let decoded: string
  try {
    decoded = decodeURIComponent(value)
  } catch {
    return choices
  }
  for (const part of decoded.split(',')) {
    const [key = '', flag] = part.split(':')
    if (isGroupKey(key) && (flag === '1' || flag === '0')) {
      choices[key] = flag === '1'
    }
  }
  return choices
}

export function serializeNavGroups(choices: NavGroupChoices): string {
  const parts = GROUP_KEYS.filter((key) => choices[key] !== undefined).map((key) => `${key}:${choices[key] ? '1' : '0'}`)
  return encodeURIComponent(parts.join(','))
}

/** The `tevrin.nav` value from a Cookie header or `document.cookie`. */
export function navGroupsCookieValue(cookieHeader: string): string | undefined {
  for (const pair of cookieHeader.split(';')) {
    const [name, ...rest] = pair.trim().split('=')
    if (name === NAV_GROUPS_COOKIE) {
      return rest.join('=')
    }
  }
  return undefined
}

function readCookie(): NavGroupChoices {
  return typeof document === 'undefined' ? {} : parseNavGroups(navGroupsCookieValue(document.cookie))
}

function writeCookie(choices: NavGroupChoices): void {
  if (typeof document === 'undefined') {
    return
  }
  const secure = window.location.protocol === 'https:' ? '; Secure' : ''
  document.cookie = `${NAV_GROUPS_COOKIE}=${serializeNavGroups(choices)}; Path=/; Max-Age=${String(ONE_YEAR)}; SameSite=Lax${secure}`
}

export interface NavGroups {
  /** Whether `key` is open; `holdsCurrentPage` opens it on this page unless the user closed it here. */
  isOpen: (key: NavGroupKey, holdsCurrentPage: boolean) => boolean
  toggle: (key: NavGroupKey, holdsCurrentPage: boolean) => void
}

/** The groups' state for the shell (shared by the sidebar and the drawer through NavGroupsContext). */
export function useNavGroups(pathname: string): NavGroups {
  const [choices, setChoices] = useState<NavGroupChoices>(readCookie)
  // The page on which the user closed the group that holds it: on any other page that group opens again.
  const [closedHere, setClosedHere] = useState<Partial<Record<NavGroupKey, string>>>({})

  const isOpen = useCallback(
    (key: NavGroupKey, holdsCurrentPage: boolean) =>
      holdsCurrentPage && closedHere[key] !== pathname ? true : (choices[key] ?? defaultGroupOpen(key)),
    [choices, closedHere, pathname],
  )

  const toggle = useCallback(
    (key: NavGroupKey, holdsCurrentPage: boolean) => {
      const next = !isOpen(key, holdsCurrentPage)
      const updated = { ...choices, [key]: next }
      writeCookie(updated)
      setChoices(updated)
      setClosedHere((prev) => {
        return { ...prev, [key]: !next && holdsCurrentPage ? pathname : undefined }
      })
    },
    [choices, isOpen, pathname],
  )

  return { isOpen, toggle }
}

/** Outside the shell (no provider) every group is open and can't be closed. */
export const NavGroupsContext = createContext<NavGroups | null>(null)

export function useNavGroupsContext(): NavGroups | null {
  return use(NavGroupsContext)
}
