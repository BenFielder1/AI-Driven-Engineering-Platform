'use client'

import { AppAccessPage } from '../../../../../features/apps/app-access-page'
import { useParams } from '../../../../../lib/navigation'

/** /apps/:appId/access (FR-486, FR-487, FR-523): the workflows the app can use, and the values their secrets need. */
export default function AppAccessRoute() {
  const { appId } = useParams<{ appId: string }>()
  return <AppAccessPage key={appId} appId={appId} />
}
