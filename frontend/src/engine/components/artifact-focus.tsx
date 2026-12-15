import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react'

/**
 * FR-568: an artefact version a Why panel's "Inputs used" link asked to open. The run page's Artifacts section opens it
 * (and scrolls to it). `seq` changes on every request, so asking for the same version again opens it again. Outside a
 * provider there is nothing to open, and the inputs show as text.
 */
export interface ArtifactFocus {
  /** FR-572: `view` "changes" opens the version's changes from the previous version (a timeline receipt). */
  target: { key: string; version: number; view?: 'content' | 'changes' } | null
  seq: number
  /** Null outside a provider (no Artifacts section to open in). */
  openArtifact: ((key: string, version: number, view?: 'content' | 'changes') => void) | null
}

const none: ArtifactFocus = { target: null, seq: 0, openArtifact: null }

const ArtifactFocusContext = createContext<ArtifactFocus>(none)

export function ArtifactFocusProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<{ target: ArtifactFocus['target']; seq: number }>({ target: null, seq: 0 })
  const openArtifact = useCallback((key: string, version: number, view?: 'content' | 'changes') => {
    setState((s) => ({ target: { key, version, ...(view ? { view } : {}) }, seq: s.seq + 1 }))
  }, [])
  const value = useMemo(() => ({ ...state, openArtifact }), [state, openArtifact])
  return <ArtifactFocusContext.Provider value={value}>{children}</ArtifactFocusContext.Provider>
}

export const useArtifactFocus = () => useContext(ArtifactFocusContext)
