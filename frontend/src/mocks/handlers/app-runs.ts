import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { appsDb, ownApp } from './apps'
import { antiforgeryFailure, currentUser, nextId, unauthenticated } from './auth'
import { seedCoachRun } from './pipeline-seeds'
import { pipelinesDb, type StoredPipelineRun } from './pipeline-store'
import { problem } from './problem'
import { projectsDb } from './projects/store'
import { seedEngineProject } from './projects'

type AppRunDto = Schemas['AppRunDto']
type AppWorkspaceDto = Schemas['AppWorkspaceDto']

/** A stored app workspace (§4.112): the DTO without its run count (counted from the runs) plus its app. */
export interface StoredAppWorkspace extends Omit<AppWorkspaceDto, 'runs'> {
  appId: string
}

/** A stored app run (FR-500): the DTO plus its app. */
export interface StoredAppRun extends AppRunDto {
  appId: string
}

/**
 * 1.0.0 M104 (FR-500, §4.112): `GET /api/apps/{appId}/runs`, `GET`/`DELETE /api/apps/{appId}/workspaces[/{id}]` as
 * AppRunEndpoints answers them, for the app's owner only (404 to anyone else, an admin included). Stored on `appsDb`, so
 * `resetAppsDb` clears them.
 */

let clock = Date.parse('2026-12-07T09:00:00Z')
const nextTime = () => new Date((clock += 60_000)).toISOString()

/**
 * Seeds a workspace for `appId`, `workflow` (default `coach`) and `subject` (default `default`): an engine project of
 * kind `app` owned by the app's owner. `hidden` makes its pack content unreadable (the owner didn't publish the pack).
 */
export function seedAppWorkspace(
  appId: string,
  { workflow = 'coach', subject = 'default', hidden = false }: { workflow?: string; subject?: string; hidden?: boolean } = {},
): StoredAppWorkspace {
  const app = appsDb.apps.find((a) => a.id === appId)
  const name = `${app?.name ?? 'App'} / ${workflow} / ${subject}`
  const project = seedEngineProject({ name, ...(app ? { members: [{ userId: app.ownerId, role: 'owner' as const }] } : {}) })
  project.kind = 'app'
  if (hidden) {
    pipelinesDb.packContentHidden.add(project.id)
  }
  const workspace: StoredAppWorkspace = {
    id: nextId(),
    appId,
    packId: nextId(),
    workflow,
    subject,
    projectId: project.id,
    projectName: name,
    createdAt: nextTime(),
  }
  appsDb.workspaces.push(workspace)
  return workspace
}

/** Seeds a listed run in `workspace` (no engine run behind it: for list tests). */
export function seedAppRun(workspace: StoredAppWorkspace, overrides: Partial<AppRunDto> = {}): StoredAppRun {
  const run: StoredAppRun = {
    id: nextId(),
    appId: workspace.appId,
    workspaceId: workspace.id,
    projectId: workspace.projectId,
    workflow: workspace.workflow,
    pipeline: 'impulse-coach',
    version: '1.0.0',
    subject: workspace.subject,
    status: 'completed',
    packStatus: 'done',
    currentStage: 'review',
    checkpoint: 3,
    approvalMode: 'advisory',
    startedAt: nextTime(),
    completedAt: null,
    ...overrides,
  }
  appsDb.appRuns.push(run)
  return run
}

/** Seeds a full engine run (the coach fixture, paused at its plan gate) in `workspace`, listed as one of the app's runs. */
export function seedAppEngineRun(workspace: StoredAppWorkspace): { app: StoredAppRun; engine: StoredPipelineRun } {
  const project = projectsDb.projects.find((p) => p.id === workspace.projectId)
  if (!project) {
    throw new Error('Unknown workspace project')
  }
  const engine = seedCoachRun(project)
  const app = seedAppRun(workspace, {
    id: engine.run.id,
    pipeline: engine.run.pipelineId,
    status: engine.run.status,
    packStatus: engine.run.packStatus,
    currentStage: engine.run.currentStage,
    checkpoint: engine.run.checkpoint,
    startedAt: engine.run.startedAt,
  })
  return { app, engine }
}

/** The owner's app (404 for anyone else, admins included: AppAccess.OwnedAppAsync). */
const ownerApp = (id: unknown) => ownApp(id)

// eslint-disable-next-line @typescript-eslint/no-unused-vars
const toWorkspaceDto = ({ appId, ...w }: StoredAppWorkspace): AppWorkspaceDto => ({
  ...w,
  runs: appsDb.appRuns.filter((r) => r.workspaceId === w.id).length,
})

// eslint-disable-next-line @typescript-eslint/no-unused-vars
const toRunDto = ({ appId, ...r }: StoredAppRun): AppRunDto => r

const invalid = (field: string, message: string) =>
  problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors: { [field]: [message] } })

const statuses: readonly string[] = ['active', 'running', 'waiting_on_gate', 'completed', 'failed', 'cancelled', 'waiting_on_input']

export const appRunHandlers = [
  http.get('*/api/apps/:appId/runs', ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const app = ownerApp(params.appId)
    if (app instanceof Response) return app
    const q = new URL(request.url).searchParams
    const limit = q.get('limit') === null ? 50 : Number(q.get('limit'))
    if (!Number.isInteger(limit) || limit < 1 || limit > 200) return invalid('limit', 'limit must be between 1 and 200.')
    const status = q.get('status')
    if (status !== null && !statuses.includes(status)) return invalid('status', `status must be one of ${statuses.join(', ')}.`)
    const subject = q.get('subject')
    if (subject !== null && !/^[A-Za-z0-9._:@-]{1,128}$/.test(subject)) return invalid('subject', 'subject is invalid.')
    const workflow = q.get('workflow')
    const version = q.get('version')
    const from = q.get('from')
    const to = q.get('to')
    if ((from !== null && Number.isNaN(Date.parse(from))) || (to !== null && Number.isNaN(Date.parse(to)))) {
      return invalid('from', 'from and to must be date-times.')
    }
    appsDb.runQueries.push(Object.fromEntries(q))
    const matching = appsDb.appRuns
      .filter((r) => r.appId === app.id)
      .filter((r) => (workflow === null || r.workflow === workflow) && (subject === null || r.subject === subject) && (status === null || r.status === status))
      .filter((r) => (version === null || r.version === version) && (from === null || Date.parse(r.startedAt) >= Date.parse(from)) && (to === null || Date.parse(r.startedAt) < Date.parse(to)))
      .sort((x, y) => y.startedAt.localeCompare(x.startedAt))
    const cursor = q.get('cursor')
    const start = cursor === null ? 0 : matching.findIndex((r) => r.id === cursor) + 1
    if (cursor !== null && start === 0) return invalid('cursor', 'cursor must be a nextCursor from a previous page.')
    const size = appsDb.runPageSize ?? limit
    const items = matching.slice(start, start + size)
    const more = start + size < matching.length
    return HttpResponse.json<Schemas['AppRunListDto']>({ items: items.map(toRunDto), nextCursor: more ? (items.at(-1)?.id ?? null) : null })
  }),

  http.get('*/api/apps/:appId/workspaces', ({ params }) => {
    if (!currentUser()) return unauthenticated()
    const app = ownerApp(params.appId)
    if (app instanceof Response) return app
    return HttpResponse.json<AppWorkspaceDto[]>(
      appsDb.workspaces
        .filter((w) => w.appId === app.id)
        .sort((x, y) => y.createdAt.localeCompare(x.createdAt))
        .map(toWorkspaceDto),
    )
  }),

  http.get('*/api/apps/:appId/workspaces/:workspaceId', ({ params }) => {
    if (!currentUser()) return unauthenticated()
    const app = ownerApp(params.appId)
    if (app instanceof Response) return app
    const found = appsDb.workspaces.find((w) => w.appId === app.id && w.id === params.workspaceId)
    return found ? HttpResponse.json<AppWorkspaceDto>(toWorkspaceDto(found)) : problem(404, 'NOT_FOUND', 'The workspace was not found.')
  }),

  // FR-333: cancel a run (project Owner); 409 RUN_NOT_ACTIVE once it has ended.
  http.post('*/api/pipeline-runs/:runId/cancel', ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const stored = pipelinesDb.runs.find((r) => r.run.id === params.runId)
    const project = stored && projectsDb.projects.find((p) => p.id === stored.run.projectId)
    const user = currentUser()
    if (!stored || !project?.members.some((m) => m.userId === user?.id)) {
      return problem(404, 'NOT_FOUND', 'The pipeline run was not found.')
    }
    if (!project.members.some((m) => m.userId === user?.id && m.role === 'owner')) {
      return problem(403, 'FORBIDDEN', 'Only project Owners can do that.')
    }
    if (['completed', 'failed', 'cancelled'].includes(stored.run.status)) {
      return problem(409, 'RUN_NOT_ACTIVE', 'The run is not active.')
    }
    stored.run = { ...stored.run, status: 'cancelled', completedAt: nextTime() }
    for (const listed of appsDb.appRuns.filter((r) => r.id === stored.run.id)) {
      listed.status = 'cancelled'
    }
    return HttpResponse.json<Schemas['PipelineRunDto']>(stored.run)
  }),

  // §4.112: deletes the workspace, its project and all its runs.
  http.delete('*/api/apps/:appId/workspaces/:workspaceId', ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const app = ownerApp(params.appId)
    if (app instanceof Response) return app
    const found = appsDb.workspaces.find((w) => w.appId === app.id && w.id === params.workspaceId)
    if (!found) return problem(404, 'NOT_FOUND', 'The workspace was not found.')
    appsDb.deletedWorkspaces.push(found.id)
    appsDb.workspaces = appsDb.workspaces.filter((w) => w.id !== found.id)
    appsDb.appRuns = appsDb.appRuns.filter((r) => r.workspaceId !== found.id)
    pipelinesDb.runs = pipelinesDb.runs.filter((r) => r.run.projectId !== found.projectId)
    projectsDb.projects = projectsDb.projects.filter((p) => p.id !== found.projectId)
    return new HttpResponse(null, { status: 204 })
  }),
]
