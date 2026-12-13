import { buildRedirectLocation } from './build-paths'

/** A C0 or C1 control character (what .NET's `char.IsControl` matches): it can smuggle `//` or `/\` past a check. */
// eslint-disable-next-line no-control-regex -- matching control characters is the point
const controlCharacter = /[\u0000-\u001f\u007f-\u009f]/

/** `/login` and `/register` (which would start sign-in again), alone or with a sub-path, query or fragment, and anything starting `/api`. */
const signInOrApi = /^\/(?:(?:login|register)(?:\/|\?|#|$)|api)/i

/**
 * Only same-origin app paths are allowed as post-sign-in destinations (no `//host`, schemes or auth pages). Anything else
 * lands on Home (FR-207, amends the 0.1.0–0.5.0 `/projects` landing). `/projects…` paths become `/build…` (FR-528).
 *
 * FR-535, §4.123: the same rules as the API's `ReturnUrls.Sanitize`: a local path that doesn't start with `//` or `/\`,
 * has no control character, isn't `/login` or `/register` (any letter case, alone or followed by `/`, `?` or `#`), and
 * doesn't start with `/api` (so `/apiary` is refused too, as the API does). `/logins` is an ordinary app path.
 */
export function safeReturnUrl(value: unknown, fallback = '/home'): string {
  if (typeof value !== 'string' || !value.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) {
    return fallback
  }
  if (controlCharacter.test(value) || signInOrApi.test(value)) {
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
