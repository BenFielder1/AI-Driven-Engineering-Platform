'use client'

import { parseLoginSearch } from '../../../features/auth/auth-search'
import { LoginPage } from '../../../features/auth/sign-in-redirect-page'
import { useSearch } from '../../../lib/navigation'

/**
 * /login (FR-538): a redirect page to `/api/auth/signin?returnUrl=`. `?error=SIGN_IN_FAILED` (FR-535), and the Git-host
 * failures `?error=GITHUB_AUTH_FAILED&reason=` and `?error=GIT_AUTH_FAILED&reason=&provider=`, show the error and Try
 * again instead; `?link=gitlab|bitbucket` shows a Git-host sign-in to link (FR-131, FR-134).
 */
export default function LoginRoute() {
  const search = useSearch(parseLoginSearch)
  return <LoginPage {...search} />
}
