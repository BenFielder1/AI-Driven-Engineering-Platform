import { buildRedirectLocation } from './build-paths'

/**
 * Only same-origin app paths are allowed as post-sign-in destinations (no `//host`, schemes or auth pages). Anything else
 * lands on Home (FR-207, amends the 0.1.0–0.5.0 `/projects` landing). `/projects…` paths become `/build…` (FR-528).
 */
export function safeReturnUrl(value: unknown, fallback = '/home'): string {
  if (typeof value !== 'string' || !value.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) {
    return fallback
  }
  if (/^\/(login|register|api)(\/|\?|#|$)/.test(value)) {
    return fallback
  }
  // FR-528, §4.124: a link from before 1.0.0 (an older notification, a bookmarked return URL) goes to /build directly.
  return buildRedirectLocation(value) ?? value
}

/** A notification `link` (a relative app path from the API) when it's a safe same-origin path, else `null`. */
export function safeAppPath(value: unknown): string | null {
  const path = safeReturnUrl(value, '')
  return path === '' ? null : path
}
