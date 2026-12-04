import { useContext, type ReactNode } from 'react'

import { usePipelines } from './hooks'
import { PipelineScopeContext, type PipelineScope } from './scope-context'

export { usePipelineProjectId, type PipelineScope } from './scope-context'

/**
 * FR-446, FR-451, FR-466: the host scopes the engine UI below it to one project's pipelines. Start run, Triggers,
 * Project artifacts and Feedback then offer only those. Without a provider every registered pipeline is in scope. Pass a
 * stable function (memoised), as it is the query's `select`. With `projectId` the pipelines (and their definitions) are
 * read through that project, so a user pack's draft pipelines are offered.
 */
export function PipelineScopeProvider({
  scope,
  projectId = null,
  children,
}: {
  scope: PipelineScope | null
  projectId?: string | null
  children: ReactNode
}) {
  return <PipelineScopeContext value={{ scope, projectId }}>{children}</PipelineScopeContext>
}

/** The registered pipelines in the host's scope (all of them without a `PipelineScopeProvider`). */
export function useScopedPipelines() {
  const { scope, projectId } = useContext(PipelineScopeContext)
  return usePipelines(scope ?? undefined, projectId)
}
