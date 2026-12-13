/**
 * 1.0.0 FR-545, §7.1: the `/self-host` marketing page is removed. The web server answers it with a permanent redirect
 * (308) to `/` before Next handles the request, as it does for the `/projects` pages (build-paths.ts), so old links
 * land on the home page.
 *
 * - The whole segment only: `/self-host`, `/self-host/` and `/self-host/…` redirect; `/self-hosting` doesn't.
 * - The query string is kept; the fragment never reaches the server.
 *
 * Pure; run by Node's type stripping too (erasable TypeScript only, no imports).
 */

/** The 308 `Location` for a request URL (path and optional query), or undefined when it isn't a retired page. */
export function retiredMarketingRedirectLocation(url: string): string | undefined {
  const match = /^\/self-host(?=$|[/?#])[^?#]*(\?[^#]*)?/s.exec(url)
  if (!match) {
    return undefined
  }
  return `/${match[1] ?? ''}`
}
