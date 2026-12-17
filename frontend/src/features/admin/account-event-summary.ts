import { channelTypeLabels } from '../projects/labels'

/**
 * 1.1.0: the account events of the audit log (no project, so they never reach a project's activity feed), worded for
 * /admin/events. `null` for any other type, which keeps the server's summary.
 */
export function describeAccountEvent(event: { type: string; payload: Record<string, unknown> }): string | null {
  switch (event.type) {
    case 'NOTIFICATION_CHANNEL_CHANGED': {
      // FR-592: {userId, channelId, type, change}; never the address or a secret.
      const type = event.payload.type
      const kind = typeof type === 'string' && Object.hasOwn(channelTypeLabels, type) ? channelTypeLabels[type as keyof typeof channelTypeLabels] : null
      const change = event.payload.change
      const verb = change === 'created' ? 'added' : change === 'deleted' ? 'removed' : 'changed'
      return kind ? `Personal notification channel ${verb} (${kind})` : `Personal notification channel ${verb}`
    }
    default:
      return null
  }
}
