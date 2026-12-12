/**
 * 1.0.0 FR-528, SPEC §4.124: SDLC pages moved from `/projects…` to `/build…` (Build projects, D-1.0.0-77). The web
 * server answers old paths with a permanent redirect (308) before Next handles the request, so bookmarks, emails,
 * notifications and links in Git-host pull requests keep working.
 *
 * - Whole segments only: `/projects` and `/projects/…` redirect; `/projectsx` and `/api/projects…` don't.
 * - The query string is kept; the fragment never reaches the server, so the browser keeps it.
 * - One rule for every path: a page that no longer exists under `/build` redirects and then gets the not-found page.
 *
 * Pure; run by Node's type stripping too (erasable TypeScript only, no imports).
 */

/** The 308 `Location` for a request URL (path and optional query), or undefined when it isn't a `/projects` page. */
export function buildRedirectLocation(url: string): string | undefined {
  const match = /^\/projects(?=$|[/?#])(.*)$/s.exec(url)
  if (!match) {
    return undefined
  }
  return `/build${match[1] ?? ''}`
}
