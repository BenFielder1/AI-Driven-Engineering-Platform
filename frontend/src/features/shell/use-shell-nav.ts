import { useQuery } from '@tanstack/react-query'

import { usePathname } from '../../lib/navigation'
import { canViewAdmin, effectiveProjectRole } from '../../lib/permissions'
import { useCurrentVersionFlags } from '../analysis/version-flags'
import type { User } from '../auth/auth-api'
import { useDeploymentSettings } from '../deployments/deployments-api'
import { projectQueryOptions, projectStateQueryOptions } from '../projects/projects-api'
import { engineProjectIdFromPath, hasSupabaseBaasDatabase, projectIdFromPath, type NavViewer } from './nav-config'
import { stageStatuses, type StageStatus } from './stage-states'

export interface ShellNav {
  pathname: string
  viewer: NavViewer
  /** Set inside /build/:id (project mode, FR-54). */
  projectId: string | undefined
  /** The project's name once loaded (shared cache with the project layout). */
  projectName: string | undefined
  /** FR-62: the project's released version (`null`: not released) once loaded. */
  releasedVersion: string | null | undefined
  /** FR-62: the version in development (`null`: none) once loaded. */
  developmentVersion: string | null | undefined
  /** FR-88/FR-91: the project has a deployment target, so the Deployments item shows. */
  deploymentsEnabled: boolean
  /** FR-153: the project has a Supabase BaaS database, so the Migrations item shows (`hasSupabaseBaasDatabase`). */
  migrationsEnabled: boolean
  /** FR-182, FR-644: the current version has existing code or a recommended stack, so the Analysis item shows. */
  analysisEnabled: boolean
  /** Lifecycle stage states once /state has loaded. */
  stages: StageStatus[] | undefined
  /** FR-445: set inside /engine/:id (engine project mode). */
  engineProjectId: string | undefined
  /**
   * The engine project's name once loaded (GET /api/projects/{id}, shared cache with its pages); `undefined` while loading,
   * and for a project the viewer can't see or that isn't an engine project. Its section nav and live updates wait for it.
   */
  engineProjectName: string | undefined
  /** FR-626: the engine project has a pack (any: its own, an official one, or a copy), so its Pack page is in the nav. */
  engineOfficialPack: boolean
  /** FR-452, FR-624: the engine project has a pack (its own, or an official one it may edit as a copy), so the Pack builder pages are in the nav. */
  engineUserPack: boolean
  /** SPEC §2: the viewer manages the engine project's triggers (Owner, or an Admin), so Triggers is in the nav. */
  engineTriggers: boolean
}

/** What the shell needs to render nav-config for the current route and viewer. */
export function useShellNav(user: User): ShellNav {
  const pathname = usePathname()
  const projectId = projectIdFromPath(pathname)
  const project = useQuery({ ...projectQueryOptions(projectId ?? ''), enabled: projectId !== undefined })
  // Only once the project loaded: a 403/404 project has no state to show (the layout explains why).
  const state = useQuery({ ...projectStateQueryOptions(projectId ?? ''), enabled: projectId !== undefined && project.isSuccess })
  // FR-153: only a data-supabase project reads the deployment settings (shared cache with Settings → Deployment).
  const supabase = projectId !== undefined && project.data?.stackPacks.includes('data-supabase') === true
  const settings = useDeploymentSettings(projectId ?? '', supabase)
  const flags = useCurrentVersionFlags(projectId, project.data?.releaseVersionId)
  const engineProjectId = engineProjectIdFromPath(pathname)
  const engineProject = useQuery({ ...projectQueryOptions(engineProjectId ?? ''), enabled: engineProjectId !== undefined })
  // Only a loaded engine project: a 403/404 or an SDLC project's id under /engine has no engine pages (the layout says so).
  const loadedEngine = engineProjectId !== undefined && engineProject.data?.kind === 'engine' ? engineProject.data : undefined
  return {
    pathname,
    viewer: { isAdmin: canViewAdmin(user) },
    projectId,
    projectName: projectId ? project.data?.name : undefined,
    releasedVersion: projectId ? project.data?.releasedVersion : undefined,
    developmentVersion: projectId ? project.data?.developmentVersion : undefined,
    deploymentsEnabled: projectId ? project.data?.deploymentsEnabled === true : false,
    migrationsEnabled: supabase && hasSupabaseBaasDatabase(project.data?.stackPacks, settings.data?.databases),
    analysisEnabled: projectId !== undefined && flags.hasPage,
    stages: projectId && state.data ? stageStatuses(state.data, { analysis: flags.hasStage }) : undefined,
    engineProjectId,
    engineProjectName: loadedEngine?.name,
    engineOfficialPack: loadedEngine?.pack != null,
    engineUserPack: loadedEngine?.pack != null,
    engineTriggers: loadedEngine !== undefined && effectiveProjectRole(user, loadedEngine.myRole) === 'owner',
  }
}
