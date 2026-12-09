'use client'

import type { ReactNode } from 'react'

import { PublicShell } from '../../features/shell/app-shell'
import { Providers } from '../providers'

/**
 * Layout for link pages opened from an email (1.0.0 FR-483: /verify-email). Unlike (public) it doesn't send signed-in
 * users away (that would drop the `#token=…` fragment), and unlike (app) it doesn't need a session.
 */
export default function LinkLayout({ children }: { children: ReactNode }) {
  return (
    <Providers>
      <PublicShell>{children}</PublicShell>
    </Providers>
  )
}
