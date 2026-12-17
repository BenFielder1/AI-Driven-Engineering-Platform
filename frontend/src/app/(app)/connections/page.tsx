'use client'

import { RedirectKeepingQuery } from '../../../lib/navigation'

/**
 * `/connections` → `/settings/connections` (FR-586, SPEC §7.1), keeping the whole query and the hash: the Connect
 * GitHub, GitLab and Bitbucket callbacks (`?error=…`, `?gitlab=connected`…) and links such as `?return=/build/new`
 * still land.
 */
export default function ConnectionsRedirectRoute() {
  return <RedirectKeepingQuery to="/settings/connections" />
}
