import { useQuery } from '@tanstack/react-query'

import { api } from '../../api/client'
import { GATE_INBOX_REFRESH_MS } from '../../engine/api/gate-hooks'
import { unwrap } from '../../engine/api/hooks'
import { engineKeys } from '../../engine/api/keys'
import type { GateInboxItem } from '../../engine/api/types'
import { inboxCanAct } from '../../engine/components/gate-inbox-row'

/** FR-566: Home's "Waiting for you" lists at most five items. */
export const WAITING_SHOWN = 5
/** The gate inbox's largest page (the API allows 1–200). */
export const WAITING_PAGE_SIZE = 200
/**
 * The inbox reads newest first, so at most this many pages are read (the newest 1,000 pending gates). Above 1,000 the
 * oldest-first list covers only those newest 1,000.
 */
export const WAITING_MAX_PAGES = 5
/** Reading stops once this many actionable gates are found: the Gates count shows "99+" from here. */
export const WAITING_ENOUGH = 100

export interface WaitingForYou {
  /** The oldest items the viewer can act on, at most `WAITING_SHOWN`. */
  items: GateInboxItem[]
  /** How many items wait for the viewer (of the pages read; at least 100 means "99+"). */
  count: number
}

/**
 * FR-565, FR-566, §4.127: the pending gates the viewer can act on (`inboxCanAct`: they may decide it, and it isn't an
 * app's gate, which its owner decides through the consumer API), oldest first. Pending inputs aren't in the gate inbox
 * data, so only gates are counted.
 */
export function waitingForYou(gates: readonly GateInboxItem[]): WaitingForYou {
  const actionable = gates
    .filter(inboxCanAct)
    .sort((a, b) => Date.parse(a.gate.createdAt) - Date.parse(b.gate.createdAt) || a.gate.id.localeCompare(b.gate.id))
  return { items: actionable.slice(0, WAITING_SHOWN), count: actionable.length }
}

/** FR-566: the Gates nav count's text: the number, or "99+" above 99. */
export function waitingCountText(count: number): string {
  return count > 99 ? '99+' : String(count)
}

/** Under `gateInboxAll`, so a gate decision anywhere refreshes Home and the Gates count with the inbox. */
export const waitingForYouKey = () => [...engineKeys.gateInboxAll(), 'waiting-for-you'] as const

/**
 * FR-566: what waits for the viewer, for Home's first section and the Gates nav count. It reads the gate inbox
 * endpoint (GET /api/pipeline-gates?status=pending, newest first) page by page, because "oldest first" and the count
 * need more than the inbox's first page. It stops at 100 actionable gates or 1,000 gates, whichever comes first, so
 * past either the five shown are the oldest of what was read, not of every pending gate. Like the inbox, it refetches on focus and every 30 s.
 */
export function useWaitingForYou() {
  return useQuery({
    queryKey: waitingForYouKey(),
    queryFn: async ({ signal }) => {
      const gates: GateInboxItem[] = []
      let cursor: string | null = null
      for (let page = 0; page < WAITING_MAX_PAGES; page++) {
        const query: { status: 'pending'; limit: number; cursor?: string } = { status: 'pending', limit: WAITING_PAGE_SIZE }
        if (cursor) {
          query.cursor = cursor
        }
        const data = unwrap(await api.GET('/api/pipeline-gates', { params: { query }, signal }))
        gates.push(...data.items)
        cursor = data.next
        if (!cursor || gates.filter(inboxCanAct).length >= WAITING_ENOUGH) {
          break
        }
      }
      return waitingForYou(gates)
    },
    refetchOnWindowFocus: 'always',
    refetchInterval: GATE_INBOX_REFRESH_MS,
    refetchIntervalInBackground: false,
  })
}
