'use client'

import { RedirectKeepingQuery } from '../../../lib/navigation'

/** `/account` → `/settings/profile` (FR-586, SPEC §7.1), keeping the query and the hash. */
export default function AccountRedirectRoute() {
  return <RedirectKeepingQuery to="/settings/profile" />
}
