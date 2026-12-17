'use client'

import { RedirectKeepingQuery } from '../../../../lib/navigation'

/**
 * `/account/connections` → `/settings/connections` (FR-586, SPEC §7.1), keeping the whole query and the hash: the
 * GitHub App's setup URL lands here with `?github=installed`, and Connect GitHub failures with
 * `?error=GITHUB_AUTH_FAILED&reason=…` (FR-81).
 */
export default function AccountConnectionsRoute() {
  return <RedirectKeepingQuery to="/settings/connections" />
}
