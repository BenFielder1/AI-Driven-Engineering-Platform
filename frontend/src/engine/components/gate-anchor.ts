import { useEffect } from 'react'

import { scrollBehavior } from '../canvas/stage-focus'

/** FR-572: the element id of a gate's card on a run page (pending or decided), so a timeline entry can open it. */
export const gateCardId = (gateId: string) => `gate-card-${gateId}`

/** Scrolls to the gate's card and moves focus to it; false when the page has no card for it. */
export function focusGateCard(gateId: string): boolean {
  const card = document.getElementById(gateCardId(gateId))
  if (!card) {
    return false
  }
  card.scrollIntoView({ block: 'start', behavior: scrollBehavior() })
  card.focus({ preventScroll: true })
  return true
}

/**
 * FR-567, FR-572: a link to a gate card (`#gate-card-<id>`, from Home or the Build activity) opens it once the page's
 * gates have loaded (`ready`).
 */
export function useGateCardFromHash(ready: boolean) {
  useEffect(() => {
    const hash = globalThis.location.hash.replace(/^#/, '')
    if (ready && hash.startsWith('gate-card-')) {
      focusGateCard(hash.slice('gate-card-'.length))
    }
  }, [ready])
}
