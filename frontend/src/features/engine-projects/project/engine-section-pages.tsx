import type { ReactNode } from 'react'

import { EmptyState } from '../../../components/shared/empty-state'
import { ErrorState, LoadingState } from '../../../components/ui/states'
import { useScopedPipelines } from '../../../engine/api/pipeline-scope'
import { usePipelineDefinitions } from '../../../engine/api/run-control-hooks'
import { usePipelineLive } from '../../../engine/live/live-bus'
import { Section } from '../../../engine/pages/run-states'
import { projectArtifactsOf } from '../../../engine/project-artifacts/model'
import { ProjectArtifactsSection } from '../../../engine/project-artifacts/project-artifacts-section'
import { canManageTriggers } from '../../../engine/run-control/access'
import { TriggersSection } from '../../../engine/triggers/triggers-section'
import { useDocumentTitle } from '../../../lib/use-document-title'
import { useEngineProject } from './engine-project-access'

function PageSection({ id, title, children }: { id: string; title: string; children: ReactNode }) {
  return (
    <section aria-labelledby={id} className="flex flex-col gap-4">
      <h2 id={id} className="text-xl">
        {title}
      </h2>
      {children}
    </section>
  )
}

/**
 * /engine/:id/artifacts (FR-446, FR-372): the project's source-of-truth artifacts that its pack's pipelines declare
 * (`scope: project`), with Add version (Contributor and up) and Lock (Owner). Empty when the pack declares none.
 */
export function EngineProjectArtifactsPage() {
  const { project, access } = useEngineProject()
  useDocumentTitle(`Project artifacts · ${project.name}`)
  usePipelineLive(project.id)
  // The same (cached) reads as the section, to tell "none declared" apart from loading and errors.
  const pipelines = useScopedPipelines()
  const definitions = usePipelineDefinitions(pipelines.data ?? [])
  const none =
    pipelines.isSuccess && !definitions.isPending && !definitions.isError && projectArtifactsOf(definitions.definitions).length === 0

  return (
    <PageSection id="engine-artifacts-title" title="Project artifacts">
      {none ? (
        <EmptyState
          variant="no_data"
          headingLevel={3}
          title="No project artifacts"
          description="This pack's pipelines declare no project artifacts. Each run keeps its own artifacts on the Runs page."
        />
      ) : (
        <ProjectArtifactsSection projectId={project.id} access={access} />
      )}
    </PageSection>
  )
}

/** /engine/:id/triggers (FR-446, FR-366): schedules and webhooks for the pack's pipelines. Owners only (SPEC §2). */
export function EngineTriggersPage() {
  const { project, access } = useEngineProject()
  useDocumentTitle(`Triggers · ${project.name}`)
  return (
    <PageSection id="engine-triggers-title" title="Triggers">
      {canManageTriggers(access) ? (
        <Section id="engine-triggers" title="Schedules and webhooks">
          <TriggersSection projectId={project.id} />
        </Section>
      ) : (
        <EmptyState
          variant="forbidden"
          headingLevel={3}
          title="Only Owners manage triggers"
          description="Schedules and webhooks start this project's runs. Ask a project Owner to change them."
        />
      )}
    </PageSection>
  )
}

/** Loading and error states shared by pages that read the pack's pipelines. */
export function pipelinesState(pipelines: ReturnType<typeof useScopedPipelines>): ReactNode {
  if (pipelines.isPending) {
    return <LoadingState label="Loading pipelines…" />
  }
  if (pipelines.isError) {
    return <ErrorState error={pipelines.error} onRetry={() => void pipelines.refetch()} title="The pipelines couldn't load" />
  }
  return null
}
