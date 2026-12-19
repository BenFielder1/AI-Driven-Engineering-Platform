import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { antiforgeryFailure, authDb, currentUser, nextId, unauthenticated } from './auth'
import { problem } from './problem'
import { toPipelineGate } from './build-run-registry'
import { pipelinesDb } from './pipeline-store'
import { projectsDb, record, roleOf, type StoredProject } from './projects'

type Notification = Schemas['NotificationDto']
type NotificationType = Schemas['NotificationType']
type Gate = Schemas['GateDto']
type PipelineGate = Schemas['PipelineGateDto']

const allTypes: readonly NotificationType[] = [
  'gate_required',
  'gate_overdue',
  'gate_reminder',
  'artifact_ready',
  'step_blocked',
  'run_failed',
  'budget_exceeded',
  'review_completed',
  'release_completed',
  'release_failed',
  'release_awaiting_merge',
  'rollback',
  'deployment_failed',
  'preview_ready',
  'connection_invalid',
  'llm_binding_cleared',
  'git_binding_cleared',
  'database_provisioning_failed',
  'database_expiring',
  'migration_failed',
  'deployment_target_attention',
  'stack_profile_ready',
  'tracker_import_failed',
]

interface StoredNotification extends Notification {
  userId: string
}

export interface StoredApprovalLink {
  token: string
  gateId: string
  projectId: string
  decision: Schemas['ApprovalLinkDecision']
  expiresAt: string
  usedAt: string | null
}

/** In-memory notifications backend for tests (reset after each test by src/test/setup.ts). */
export const notificationsDb = {
  items: [] as StoredNotification[],
  muted: new Map<string, NotificationType[]>(),
  links: [] as StoredApprovalLink[],
}

export function resetNotificationsDb() {
  notificationsDb.items = []
  notificationsDb.muted = new Map()
  notificationsDb.links = []
}

let clock = Date.parse('2026-09-01T12:00:00Z')

/** Seeds a notification for the signed-in user (newer than every earlier seed unless `createdAt` is given). */
export function seedNotification(overrides: Partial<StoredNotification> = {}): StoredNotification {
  clock += 60_000
  const n: StoredNotification = {
    id: nextId(),
    userId: authDb.currentUserId ?? '',
    projectId: null,
    projectName: null,
    type: 'gate_required',
    title: 'Specification approval needs a decision',
    body: 'Inventory tracker is waiting for an Owner.',
    link: '/build',
    readAt: null,
    createdAt: new Date(clock).toISOString(),
    ...overrides,
  }
  notificationsDb.items.push(n)
  return n
}

/** Seeds `count` notifications numbered from 1 (oldest) to `count` (newest). */
export function seedNotifications(count: number, overrides: Partial<StoredNotification> = {}) {
  return Array.from({ length: count }, (_, i) => seedNotification({ title: `Notification ${String(i + 1)}`, ...overrides }))
}

/** Seeds a one-click approval link for a gate of a project (valid for 72 hours unless overridden). */
export function seedApprovalLink(overrides: Partial<StoredApprovalLink> & Pick<StoredApprovalLink, 'gateId' | 'projectId'>) {
  const link: StoredApprovalLink = {
    token: `tok_${nextId().slice(-6)}`,
    decision: 'approve',
    expiresAt: new Date(Date.now() + 72 * 3600_000).toISOString(),
    usedAt: null,
    ...overrides,
  }
  notificationsDb.links.push(link)
  return link
}

const mine = (userId: string) =>
  notificationsDb.items
    .filter((n) => n.userId === userId)
    .sort((a, b) => b.createdAt.localeCompare(a.createdAt) || b.id.localeCompare(a.id))

const unreadCount = (userId: string) => mine(userId).filter((n) => n.readAt === null).length

const toDto = (n: StoredNotification): Notification => ({
  id: n.id,
  projectId: n.projectId,
  projectName: n.projectName,
  type: n.type,
  title: n.title,
  body: n.body,
  link: n.link,
  readAt: n.readAt,
  createdAt: n.createdAt,
})

/** FR-48, FR-613: the gate a link decides: a Build gate (the project store) or an engine or app run's gate. */
type LinkedGate = { kind: 'build'; gate: Gate } | { kind: 'run'; gate: PipelineGate; replace: (next: PipelineGate) => void }

function linkedGate(project: StoredProject, gateId: string): LinkedGate | undefined {
  if (project.kind === 'sdlc') {
    const gate = project.gates.find((g) => g.id === gateId)
    return gate ? { kind: 'build', gate } : undefined
  }
  for (const stored of pipelinesDb.runs.filter((r) => r.run.projectId === project.id)) {
    const gate = stored.gates.find((g) => g.id === gateId)
    if (gate) {
      return {
        kind: 'run',
        gate,
        replace: (next) => {
          stored.gates = stored.gates.map((g) => (g.id === next.id ? next : g))
        },
      }
    }
  }
  return undefined
}

/** FR-48: shared checks of GET and POST /api/approvals/:token (owner of the gate's project; used; expired). */
function linkAccess(
  token: unknown,
): { link: StoredApprovalLink; linked: LinkedGate; project: StoredProject; userId: string } | Response {
  const user = currentUser()
  if (!user) {
    return unauthenticated()
  }
  const link = notificationsDb.links.find((l) => l.token === token)
  const project = link ? projectsDb.projects.find((p) => p.id === link.projectId) : undefined
  const linked = link && project ? linkedGate(project, link.gateId) : undefined
  if (!link || !project || !linked) {
    return problem(404, 'NOT_FOUND', 'The approval link was not found.')
  }
  if (roleOf(project, user.id) !== 'owner' && user.systemRole !== 'admin') {
    return problem(403, 'FORBIDDEN', 'Only Owners of the project can use this link.')
  }
  if (link.usedAt) {
    return problem(409, 'LINK_USED', 'The approval link was already used.')
  }
  if (Date.parse(link.expiresAt) <= Date.now()) {
    return problem(410, 'LINK_EXPIRED', 'The approval link has expired.')
  }
  return { link, linked, project, userId: user.id }
}

/** FR-613: the link's gate as the engine's gate (one shape for every project kind). */
const pipelineGateOf = (project: StoredProject, linked: LinkedGate): PipelineGate =>
  linked.kind === 'build' ? toPipelineGate(project, linked.gate) : linked.gate

/** FR-613: the page the gate is shown on. */
function pagePathOf(project: StoredProject, gate: PipelineGate): string {
  if (project.kind === 'engine') {
    return `/engine/${project.id}/runs/${gate.runId}`
  }
  return project.kind === 'app' ? '/gates' : `/build/${project.id}`
}

export const notificationHandlers = [
  // FR-47: the caller's notifications, newest first; `before` is the previous page's `nextBefore` (an id here).
  http.get('*/api/me/notifications', ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const url = new URL(request.url)
    const limit = Number(url.searchParams.get('limit') ?? '50')
    if (!Number.isInteger(limit) || limit < 1 || limit > 100) {
      return problem(400, 'VALIDATION', 'Invalid paging.', { errors: { limit: ['Use a limit from 1 to 100.'] } })
    }
    let items = mine(user.id)
    if (url.searchParams.get('unreadOnly') === 'true') {
      items = items.filter((n) => n.readAt === null)
    }
    const before = url.searchParams.get('before')
    if (before) {
      const index = items.findIndex((n) => n.id === before)
      if (index < 0) {
        return problem(400, 'VALIDATION', 'Invalid cursor.', { errors: { before: ['Not a nextBefore value.'] } })
      }
      items = items.slice(index + 1)
    }
    const page = items.slice(0, limit)
    const last = page.at(-1)
    return HttpResponse.json<Schemas['NotificationPageDto']>({
      items: page.map(toDto),
      unreadCount: unreadCount(user.id),
      nextBefore: items.length > limit && last ? last.id : null,
    })
  }),

  http.get('*/api/me/notifications/unread-count', () => {
    const user = currentUser()
    return user
      ? HttpResponse.json<Schemas['UnreadNotificationCountDto']>({ unreadCount: unreadCount(user.id) })
      : unauthenticated()
  }),

  http.patch('*/api/me/notifications/:id/read', async ({ request, params }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    await record(request)
    const n = mine(user.id).find((x) => x.id === params.id)
    if (!n) {
      return problem(404, 'NOT_FOUND', 'The notification was not found.')
    }
    n.readAt ??= new Date().toISOString()
    return new HttpResponse(null, { status: 204 })
  }),

  http.post('*/api/me/notifications/read-all', async ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    await record(request)
    const now = new Date().toISOString()
    for (const n of mine(user.id)) {
      n.readAt ??= now
    }
    return new HttpResponse(null, { status: 204 })
  }),

  // §2: in-app preferences (muted types).
  http.get('*/api/me/notification-preferences', () => {
    const user = currentUser()
    return user
      ? HttpResponse.json<Schemas['NotificationPreferencesDto']>({ mutedTypes: notificationsDb.muted.get(user.id) ?? [] })
      : unauthenticated()
  }),

  http.put('*/api/me/notification-preferences', async ({ request }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const body = (await record(request)) as Schemas['UpdateNotificationPreferencesRequest'] | null
    const muted = body?.mutedTypes ?? []
    if (muted.some((t) => !allTypes.includes(t))) {
      return problem(400, 'VALIDATION', 'Unknown type.', { errors: { mutedTypes: ['Unknown notification type.'] } })
    }
    notificationsDb.muted.set(user.id, [...new Set(muted)])
    return HttpResponse.json<Schemas['NotificationPreferencesDto']>({ mutedTypes: notificationsDb.muted.get(user.id) ?? [] })
  }),

  // FR-48, FR-613: the confirmation view of a one-click approval link (a gate of any project kind).
  http.get('*/api/approvals/:token', ({ params }) => {
    const a = linkAccess(params.token)
    if (a instanceof Response) {
      return a
    }
    const { link, linked, project } = a
    const gate = pipelineGateOf(project, linked)
    const artifactType = linked.kind === 'build' ? linked.gate.artifactType : null
    return HttpResponse.json<Schemas['ApprovalLinkViewDto']>({
      gateId: gate.id,
      projectId: link.projectId,
      projectName: project.name,
      gateType: gate.type,
      gateTitle: gate.title,
      runId: gate.runId,
      projectKind: project.kind,
      pagePath: pagePathOf(project, gate),
      decision: link.decision,
      artifactSummary:
        artifactType && gate.artifactVersion !== null
          ? { type: artifactType, version: gate.artifactVersion, title: 'Inventory tracker specification' }
          : null,
      expiresAt: link.expiresAt,
      status: gate.status === 'pending' ? 'valid' : 'gate_closed',
    })
  }),

  // FR-48, FR-613: confirm the link's decision (uses up the link); the decided gate as the engine's gate.
  http.post('*/api/approvals/:token', async ({ request, params }) => {
    const rejected = antiforgeryFailure(request)
    if (rejected) {
      return rejected
    }
    const a = linkAccess(params.token)
    if (a instanceof Response) {
      return a
    }
    const body = (await record(request)) as Schemas['ConfirmApprovalLinkRequest'] | null
    const { link, linked, project, userId } = a
    if (linked.gate.status !== 'pending') {
      return problem(409, 'GATE_NOT_PENDING', 'Only pending gates can be decided.')
    }
    const user = authDb.users.find((u) => u.id === userId)
    const now = new Date().toISOString()
    const status = link.decision === 'approve' ? 'approved' : 'rejected'
    const comment = body?.comment?.trim() ? body.comment : null
    let decided: PipelineGate
    if (linked.kind === 'build') {
      const gate = linked.gate
      gate.status = status
      gate.decidedAt = now
      gate.decidedBy = { id: userId, name: user?.name ?? 'Unknown', isSystem: false }
      gate.comment = comment
      gate.overdue = false
      decided = toPipelineGate(project, gate)
    } else {
      decided = { ...linked.gate, status, decidedAt: now, decidedByUserId: userId, decidedByName: user?.name ?? null, comment, overdue: false }
      linked.replace(decided)
    }
    for (const l of notificationsDb.links.filter((x) => x.gateId === decided.id)) {
      l.usedAt = now
    }
    return HttpResponse.json<PipelineGate>(decided)
  }),
]
