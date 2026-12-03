import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react'

/**
 * FR-450: the stage picked in the run graph (or its list). The run view's timeline scrolls to and marks that stage's
 * entries, and its artifacts open the stage's output. `seq` changes on every pick, so picking the same stage again
 * scrolls again.
 */
export interface StageFocus {
  stageId: string | null
  seq: number
  focusStage: (stageId: string) => void
}

const noFocus: StageFocus = { stageId: null, seq: 0, focusStage: () => undefined }

const StageFocusContext = createContext<StageFocus>(noFocus)

export function StageFocusProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<{ stageId: string | null; seq: number }>({ stageId: null, seq: 0 })
  const focusStage = useCallback((stageId: string) => {
    setState((s) => ({ stageId, seq: s.seq + 1 }))
  }, [])
  const value = useMemo(() => ({ ...state, focusStage }), [state, focusStage])
  return <StageFocusContext.Provider value={value}>{children}</StageFocusContext.Provider>
}

/** The picked stage; outside a provider nothing is picked and picking does nothing. */
export const useStageFocus = () => useContext(StageFocusContext)

/** Smooth scrolling, unless the user prefers reduced motion (FR-205). */
export function scrollBehavior(): ScrollBehavior {
  const reduce = typeof globalThis.matchMedia === 'function' && globalThis.matchMedia('(prefers-reduced-motion: reduce)').matches
  return reduce ? 'auto' : 'smooth'
}
