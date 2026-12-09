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
  // FR-453, FR-454, FR-458, FR-459: a user pack's builder pages (artefact templates are `templates`: `artifacts` is
  // Project artifacts, FR-446).
  agents: '/engine/$id/agents',
  agent: '/engine/$id/agents/$key',
  templates: '/engine/$id/templates',
  template: '/engine/$id/templates/$key',
  // FR-455: HTTP tools, with the pack's secrets on the list page.
  tools: '/engine/$id/tools',
  tool: '/engine/$id/tools/$key',
  // FR-513: rules, with the tester on each rule's page (FR-514).
  rules: '/engine/$id/rules',
  rule: '/engine/$id/rules/$key',
  flows: '/engine/$id/flows',
  flow: '/engine/$id/flows/$key',
  pipelines: '/engine/$id/pipelines',
  pipeline: '/engine/$id/pipelines/$key',
  // FR-479–FR-482, FR-522: versions, the listing, invites and who provides each secret.
  publish: '/engine/$id/publish',
} as const

/** An engine project bound to an official pack (FR-451): it has a Pack page and no builder pages. */
export const isOfficialPack = (project: Project) => project.pack?.kind === 'official'

/** FR-452: a blank or imported engine project owns a user pack, edited on the builder pages. */
export const isUserPack = (project: Project) => project.pack?.kind === 'user'

/**
 * FR-443, FR-451, FR-466: the pipelines an engine project may run are its pack's. An official pack's pipelines carry the
 * pack's slug as their `packId` (the registry's pack id). A user pack's draft pipelines are read through the project
 * (`pipelineProjectId`), which lists only them, so all of those are in scope. A project with no pack runs none.
 */
export function packScope(project: Project): PipelineScope {
  if (isUserPack(project)) {
    return () => true
  }
  const packId = project.pack?.slug ?? null
  return (pipeline) => packId !== null && pipeline.packId === packId
}

/** FR-466: a user pack's pipelines and definitions are read through its project; an official pack's from the registry. */
export const pipelineProjectId = (project: Project): string | null => (isUserPack(project) ? project.id : null)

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
