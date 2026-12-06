'use client'

import { AppDetailPage } from '../../../../features/apps/app-detail-page'
import { useParams } from '../../../../lib/navigation'

/** /apps/:appId (FR-476): the app's credentials, endpoints and actions (never its secret). */
export default function AppDetailRoute() {
  const { appId } = useParams<{ appId: string }>()
  return <AppDetailPage key={appId} appId={appId} />
}
