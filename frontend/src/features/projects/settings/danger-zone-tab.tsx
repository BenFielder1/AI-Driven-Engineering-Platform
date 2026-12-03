import { gitHostTerms, unknownGitHost } from '../../../lib/git-host'
import { RollbackSection } from '../../release/rollback-section'
import { useProjectSettings, useProjectState, type Project } from '../projects-api'
import { DeleteProjectSection } from './delete-project-section'

/** Settings → Danger zone: roll back (FR-44, FR-45) and delete with typed-name confirmation (FR-7, SPEC §7). */
export function DangerZoneTab({ project }: { project: Project }) {
  // FR-140: the Git host named in the awaiting-merge reason comes from the recorded PR/MR, then the project's settings
  // (this tab is Owner-only); neutral wording until one loads, or if neither can.
  const state = useProjectState(project.id)
  const settings = useProjectSettings(project.id, true)
  const provider = state.data?.pullRequest?.provider ?? settings.data?.git.mode

  return (
    <div className="flex max-w-2xl flex-col gap-6">
      <h2 className="text-xl">Danger zone</h2>

      <RollbackSection
        projectId={project.id}
        developmentVersion={project.developmentVersion}
        releasedVersion={project.releasedVersion}
        currentCheckpoint={project.checkpoint}
        awaitingMerge={project.status === 'awaiting_merge'}
        host={provider ? gitHostTerms(provider) : unknownGitHost}
      />

      <DeleteProjectSection project={project} afterDelete="/projects" />
    </div>
  )
}
