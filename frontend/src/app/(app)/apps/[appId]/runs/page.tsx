'use client'

import { AppRunsPage } from '../../../../../features/apps/app-runs-page'
import { useParams } from '../../../../../lib/navigation'

/** /apps/:appId/runs (FR-500, SPEC §7): the app's runs and workspaces. */
export default function AppRunsRoute() {
  const { appId } = useParams<{ appId: string }>()
  return <AppRunsPage key={appId} appId={appId} />
}
