/**
 * FR-644: "Connect …" on the Analysis page opens Connections in the same tab, which then offers the way back. Kept in session
 * storage like the new-project wizard's draft (FR-159), so it also survives a Git host's sign-in page. Only ids and names.
 */
export const ANALYSIS_RETURN_KEY = 'tevrin.analysis-return'

export interface AnalysisReturn {
  projectId: string
  projectName: string
  /** The layer whose connection was missing: the row to come back to. */
  layer: string
}

export function saveAnalysisReturn(value: AnalysisReturn): void {
  try {
    window.sessionStorage.setItem(ANALYSIS_RETURN_KEY, JSON.stringify(value))
  } catch {
    // Blocked storage: Connections just doesn't offer the way back.
  }
}

/** The stored JSON as it is (a stable value for `useSyncExternalStore`). */
export function readAnalysisReturnText(): string | null {
  try {
    return typeof window === 'undefined' ? null : window.sessionStorage.getItem(ANALYSIS_RETURN_KEY)
  } catch {
    return null
  }
}

export function parseAnalysisReturn(text: string | null): AnalysisReturn | null {
  if (!text) {
    return null
  }
  try {
    const v = JSON.parse(text) as Partial<Record<keyof AnalysisReturn, unknown>> | null
    return typeof v?.projectId === 'string' && typeof v.projectName === 'string' && typeof v.layer === 'string'
      ? { projectId: v.projectId, projectName: v.projectName, layer: v.layer }
      : null
  } catch {
    return null
  }
}

export function clearAnalysisReturn(): void {
  try {
    window.sessionStorage.removeItem(ANALYSIS_RETURN_KEY)
  } catch {
    // Blocked storage: nothing to remove.
  }
}
