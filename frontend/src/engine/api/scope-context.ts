import { createContext, useContext } from 'react'

import type { PipelineSummary } from './types'

/** Which registered pipelines a project may run (FR-443: an engine project runs only its pack's). */
export type PipelineScope = (pipeline: PipelineSummary) => boolean

export interface ScopeValue {
  scope: PipelineScope | null
  /**
   * FR-466: the project the pipelines are read through (`GET /api/pipelines?projectId=`, and its definitions with the
   * same `projectId`). A project with its own user pack runs its draft pipelines, which only that project can read.
   */
  projectId: string | null
}

export const PipelineScopeContext = createContext<ScopeValue>({ scope: null, projectId: null })

/** FR-466: the project the host reads pipelines and definitions through, or `null` (the registry). */
export function usePipelineProjectId(): string | null {
  return useContext(PipelineScopeContext).projectId
}
