import { createContext, useContext, type ReactNode } from 'react'

import { usePipelines } from './hooks'
import type { PipelineSummary } from './types'

/** Which registered pipelines a project may run (FR-443: an engine project runs only its pack's). */
export type PipelineScope = (pipeline: PipelineSummary) => boolean

const PipelineScopeContext = createContext<PipelineScope | null>(null)

/**
 * FR-446, FR-451: the host scopes the engine UI below it to one project's pipelines. Start run, Triggers, Project
 * artifacts and Feedback then offer only those. Without a provider every registered pipeline is in scope. Pass a stable
 * function (memoised), as it is the query's `select`.
 */
export function PipelineScopeProvider({ scope, children }: { scope: PipelineScope | null; children: ReactNode }) {
  return <PipelineScopeContext value={scope}>{children}</PipelineScopeContext>
}

/** The registered pipelines in the host's scope (all of them without a `PipelineScopeProvider`). */
export function useScopedPipelines() {
  return usePipelines(useContext(PipelineScopeContext) ?? undefined)
}
