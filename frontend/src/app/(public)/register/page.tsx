'use client'

import { parseRegisterSearch } from '../../../features/auth/auth-search'
import { RegisterPage } from '../../../features/auth/sign-in-redirect-page'
import { useSearch } from '../../../lib/navigation'

/** /register (FR-538): a redirect page to `/api/auth/signin?returnUrl=&prompt=create`. */
export default function RegisterRoute() {
  const { returnUrl } = useSearch(parseRegisterSearch)
  return <RegisterPage returnUrl={returnUrl} />
}
