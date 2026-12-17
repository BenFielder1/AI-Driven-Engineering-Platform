'use client'

import { SecurityPage } from '../../../../features/settings/security-page'
import { useSearch } from '../../../../lib/navigation'

const str = (v: unknown) => (typeof v === 'string' && v ? v : undefined)

/** /settings/security (FR-588): a GitHub link failure lands here with `?error=GITHUB_AUTH_FAILED&reason=…` (FR-2). */
export default function SettingsSecurityRoute() {
  const { error, reason } = useSearch((search) => ({ error: str(search.error), reason: str(search.reason) }))
  return <SecurityPage githubError={error === 'GITHUB_AUTH_FAILED' ? { reason } : undefined} />
}
