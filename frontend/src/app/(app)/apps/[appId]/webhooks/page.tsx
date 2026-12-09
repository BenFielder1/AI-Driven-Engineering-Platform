'use client'

import { AppWebhooksPage } from '../../../../../features/apps/app-webhooks-page'
import { useParams } from '../../../../../lib/navigation'

/** /apps/:appId/webhooks (FR-498, SPEC §7): the app's webhooks and their deliveries. */
export default function AppWebhooksRoute() {
  const { appId } = useParams<{ appId: string }>()
  return <AppWebhooksPage key={appId} appId={appId} />
}
