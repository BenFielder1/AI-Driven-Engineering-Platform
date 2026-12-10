'use client'

import { AppSettingsPage } from '../../../../../features/apps/app-settings-page'
import { useParams } from '../../../../../lib/navigation'

/** /apps/:appId/settings (FR-497, SPEC §7): the app's LLM binding. */
export default function AppSettingsRoute() {
  const { appId } = useParams<{ appId: string }>()
  return <AppSettingsPage key={appId} appId={appId} />
}
