'use client'

import type { ReactNode } from 'react'

import { SettingsLayout } from '../../../features/settings/settings-layout'

/** /settings/* (FR-586): the Settings area's own navigation beside each page. */
export default function SettingsRouteLayout({ children }: { children: ReactNode }) {
  return <SettingsLayout>{children}</SettingsLayout>
}
