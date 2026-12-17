'use client'

import { RedirectKeepingQuery } from '../../../lib/navigation'

/** `/settings` → `/settings/profile` (FR-586), keeping the query and the hash. */
export default function SettingsIndexRoute() {
  return <RedirectKeepingQuery to="/settings/profile" />
}
