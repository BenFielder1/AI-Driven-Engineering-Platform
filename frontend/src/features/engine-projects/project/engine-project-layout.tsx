import { useMemo, type ReactNode } from 'react'

import { EmptyState } from '../../../components/shared/empty-state'
import { SkeletonPage } from '../../../components/shared/skeletons'
import { Badge } from '../../../components/ui/badge'
import { buttonClasses } from '../../../components/ui/button-classes'
import { ErrorState } from '../../../components/ui/states'
import { PipelineScopeProvider } from '../../../engine/api/pipeline-scope'
import { isApiError } from '../../../lib/errors'
import { Link } from '../../../lib/navigation'
import { useDocumentTitle } from '../../../lib/use-document-title'
import { LlmRefusalAgentsProvider } from '../../pack-builder/agents/llm-refusal-agents'
import { currentView, ProjectContext, ReleaseViewContext } from '../../projects/project-context'
import { useProject, type Project } from '../../projects/projects-api'
import { packScope, pipelineProjectId } from './engine-project-access'

function EngineProjectNotFound() {
  useDocumentTitle('Engine project not found')
  return (
    <EmptyState
      variant="no_data"
      headingLevel={1}
      title="Engine project not found"
      description="It may have been deleted, or you may not be a member. Ask a project Owner to add you."
      action={
        <Link to="/engine" className={buttonClasses('secondary')}>
          Back to engine projects
        </Link>
      }
      className="my-6"
    />
  )
}

/**
 * The engine project's name, pack and description. Its pages are in the sidebar (FR-445, FR-446: one nav, as SDLC
 * projects have), so there is no tab bar here.
 */
function EngineProjectHeader({ project }: { project: Project }) {
  return (
    // Not PageHeader: each page sets its own document title.
    <header className="mb-6 min-w-0">
      <h1 className="text-2xl break-words sm:text-3xl">{project.name}</h1>
      <div className="mt-2 flex flex-wrap items-center gap-2 text-sm text-muted-foreground">
        {project.pack && (
          <>
            <span>{project.pack.title}</span>
            <Badge tone={project.pack.kind === 'official' ? 'info' : 'neutral'}>
              {project.pack.kind === 'official' ? 'Official pack' : 'Own pack'}
            </Badge>
          </>
        )}
      </div>
      {project.description && <p className="mt-2 text-sm text-muted-foreground">{project.description}</p>}
    </header>
  )
}

/**
 * /engine/:id layout (FR-446): loads the project and shows its name and pack (the sidebar has its pages). A project that isn't
 * there, that the user can't see (403 or 404, SPEC §7: forbidden is not found) or that isn't an engine project shows
 * "Engine project not found". Below it the project is in `ProjectContext` (so the shared settings and access helpers
 * work) and the engine UI is scoped to the pack's pipelines (FR-451).
 */
export function EngineProjectLayout({ projectId, children }: { projectId: string; children: ReactNode }) {
  const project = useProject(projectId)
  const loaded = project.data
  const scope = useMemo(() => (loaded ? packScope(loaded) : null), [loaded])

  if (project.isPending) {
    return <SkeletonPage />
  }
  if (project.isError) {
    if (isApiError(project.error, 'NOT_FOUND') || isApiError(project.error, 'FORBIDDEN')) {
      return <EngineProjectNotFound />
    }
    return <ErrorState error={project.error} onRetry={() => void project.refetch()} title="The engine project couldn't load" />
  }
  if (project.data.kind !== 'engine') {
    return <EngineProjectNotFound />
  }
  return (
    <ProjectContext value={project.data}>
      <ReleaseViewContext value={currentView}>
        <PipelineScopeProvider scope={scope} projectId={pipelineProjectId(project.data)}>
          <EngineProjectHeader project={project.data} />
          <LlmRefusalAgentsProvider>{children}</LlmRefusalAgentsProvider>
        </PipelineScopeProvider>
      </ReleaseViewContext>
    </ProjectContext>
  )
}
