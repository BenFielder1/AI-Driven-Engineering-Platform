import { ErrorState, LoadingState } from '../../components/ui/states'
import { useScopedPipelines } from '../api/pipeline-scope'
import { usePipelineDefinitions } from '../api/run-control-hooks'
import { Section } from '../pages/run-states'
import type { PipelineAccess } from '../run-control/access'
import { projectArtifactsOf } from './model'
import { ProjectArtifactCard } from './project-artifact-card'

const SECTION_ID = 'pipeline-project-artifacts'
const SECTION_TITLE = 'Project artifacts'

/**
 * FR-372 Project artifacts on the Pipeline tab: every `scope: project` artifact the registered pipelines declare (once
 * per key, D-0.8.0-19), each from its definition entry alone (title, format, schema), so any pack's source-of-truth
 * artifacts render here. Hidden when no pipeline declares one. States: loading, error, and per artifact loading,
 * error and empty; Viewers get the list without Add version or Lock.
 */
export function ProjectArtifactsSection({ projectId, access }: { projectId: string; access: PipelineAccess }) {
  const pipelines = useScopedPipelines()
  const definitions = usePipelineDefinitions(pipelines.data ?? [])

  if (pipelines.isPending || (pipelines.isSuccess && definitions.isPending)) {
    return (
      <Section id={SECTION_ID} title={SECTION_TITLE}>
        <LoadingState label="Loading project artifacts…" />
      </Section>
    )
  }
  if (pipelines.isError || definitions.isError) {
    return (
      <Section id={SECTION_ID} title={SECTION_TITLE}>
        <ErrorState
          error={pipelines.error ?? definitions.error}
          onRetry={() => {
            if (pipelines.isError) {
              void pipelines.refetch()
            }
            definitions.refetch()
          }}
          title="The project artifacts couldn't load"
        />
      </Section>
    )
  }
  const artifacts = projectArtifactsOf(definitions.definitions)
  if (artifacts.length === 0) {
    return null
  }
  return (
    <Section id={SECTION_ID} title={SECTION_TITLE}>
      <p className="mb-3 text-sm text-muted-foreground">
        The project’s source material. A run reads the newest locked version of each when it starts.
      </p>
      <div className="flex flex-col gap-4">
        {artifacts.map((artifact) => (
          <ProjectArtifactCard key={artifact.key} projectId={projectId} artifact={artifact} access={access} />
        ))}
      </div>
    </Section>
  )
}
