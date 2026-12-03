import type { PipelineScope } from '../../../engine/api/pipeline-scope'
import type { PipelineAccess } from '../../../engine/run-control/access'
import { useProjectAccess } from '../../projects/project-context'
import type { Project } from '../../projects/projects-api'

/** Route patterns of an engine project's pages (FR-446), for `Link to` and `navigate`. */
export const engineRoutes = {
  overview: '/engine/$id',
  runs: '/engine/$id/runs',
  run: '/engine/$id/runs/$runId',
  replay: '/engine/$id/runs/$runId/replay',
  artifacts: '/engine/$id/artifacts',
  triggers: '/engine/$id/triggers',
  pack: '/engine/$id/pack',
  settings: '/engine/$id/settings/$section',
} as const

/** An engine project bound to an official pack (FR-451): it has a Pack page and no builder pages. */
export const isOfficialPack = (project: Project) => project.pack?.kind === 'official'

/**
 * FR-443, FR-451: the pipelines an engine project may run are its pack's. An official pack's pipelines carry the pack's
 * slug as their `packId` (the registry's pack id). A project with no pack (or an unpublished user pack, until PR 3
 * registers user packs) runs none.
 */
export function packScope(project: Project): PipelineScope {
  const packId = project.pack?.slug ?? null
  return (pipeline) => packId !== null && pipeline.packId === packId
}

export interface EngineProjectAccess {
  project: Project
  /** The viewer's effective role for the engine UI (an Admin who isn't a member acts as Owner, SPEC §2). */
  access: PipelineAccess
}

/** The loaded engine project and the viewer's access, inside the /engine/:id layout. */
export function useEngineProject(): EngineProjectAccess {
  const { project, role, user } = useProjectAccess()
  return { project, access: { role, userId: user?.id ?? null } }
}
