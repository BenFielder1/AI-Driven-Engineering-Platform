'use client'

import { AppRunDetailPage } from '../../../../../../features/apps/app-run-detail-page'
import { useParams } from '../../../../../../lib/navigation'

/** /apps/:appId/runs/:runId (FR-500, SPEC §7): one of the app's runs. */
export default function AppRunRoute() {
  const { appId, runId } = useParams<{ appId: string; runId: string }>()
  return <AppRunDetailPage key={`${appId}:${runId}`} appId={appId} runId={runId} />
}
