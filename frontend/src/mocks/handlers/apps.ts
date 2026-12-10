import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { antiforgeryFailure, currentUser, nextId, unauthenticated } from './auth'
import type { StoredAppRun, StoredAppWorkspace } from './app-runs'
import type { StoredAppWebhook, StoredAppWebhookDelivery } from './app-webhooks'
import { problem } from './problem'

type DeveloperAppDto = Schemas['DeveloperAppDto']
type DeveloperAppDetailDto = Schemas['DeveloperAppDetailDto']
type DeveloperAppEndpointsDto = Schemas['DeveloperAppEndpointsDto']

/** A stored mock app: the list DTO plus its owner and current secret (never returned except once). */
export interface StoredApp extends DeveloperAppDto {
  ownerId: string
  secret: string
  /** FR-497: the app's LLM binding as stored (all null: none). */
  llm: Schemas['SetAppLlmBindingRequest']
}

/** §9.5: the dev-loop endpoints (`App:AuthBaseUrl`, `App:ConsumerBaseUrl`). */
export const appEndpoints: DeveloperAppEndpointsDto = {
  tokenEndpoint: 'http://localhost:5081/connect/token',
  registrationEndpoint: 'http://localhost:5081/connect/register',
  consumerApiBaseUrl: 'http://localhost:5082',
}

/** In-memory developer apps for tests (reset after each test by src/test/setup.ts). */
export const appsDb = {
  apps: [] as StoredApp[],
  /** Unused, unexpired initial access tokens per user id (FR-475: at most 5). */
  initialAccessTokens: new Map<string, number>(),
  /** Requests are authenticated with a PAT, so browser-session routes answer 403 FORBIDDEN (FR-473, FR-475). */
  viaPat: false,
  /** Every PUT /api/apps/{appId}/llm body (FR-497), to assert what was sent. */
  llmBodies: [] as Schemas['SetAppLlmBindingRequest'][],
  /** FR-500, §4.112: the apps' workspaces and runs (src/mocks/handlers/app-runs.ts). */
  workspaces: [] as StoredAppWorkspace[],
  appRuns: [] as StoredAppRun[],
  /** Every workspace id deleted through DELETE /api/apps/{appId}/workspaces/{id}. */
  deletedWorkspaces: [] as string[],
  /** The query of every GET /api/apps/{appId}/runs (FR-500), to assert the filters sent. */
  runQueries: [] as Record<string, string>[],
  /** Test knob: the page size GET /api/apps/{appId}/runs uses instead of the requested `limit` (paging tests). */
  runPageSize: null as number | null,
  /** FR-498: the apps' webhooks and their deliveries (src/mocks/handlers/app-webhooks.ts). */
  webhooks: [] as StoredAppWebhook[],
  webhookDeliveries: [] as StoredAppWebhookDelivery[],
  /** The query of every GET …/webhooks/{id}/deliveries, to assert the paging sent. */
  deliveryQueries: [] as Record<string, string>[],
}

export function resetAppsDb() {
  appsDb.apps = []
  appsDb.llmBodies = []
  appsDb.workspaces = []
  appsDb.appRuns = []
  appsDb.deletedWorkspaces = []
  appsDb.runQueries = []
  appsDb.runPageSize = null
  appsDb.webhooks = []
  appsDb.webhookDeliveries = []
  appsDb.deliveryQueries = []
  appsDb.initialAccessTokens = new Map()
  appsDb.viaPat = false
}

let secretCounter = 0
const newSecret = () => {
  secretCounter += 1
  return `tevrin_cs_${String(secretCounter).padStart(43, 'A')}`
}

/** Seeds an app owned by the signed-in user (or `ownerId`). */
export function seedApp(overrides: Partial<StoredApp> = {}): DeveloperAppDto {
  const id = overrides.id ?? nextId()
  const app: StoredApp = {
    id,
    name: 'Acme bot',
    description: null,
    websiteUrl: null,
    clientId: `app_${id.replaceAll('-', '')}`,
    status: 'active',
    workflowCount: 0,
    createdAt: '2026-12-06T10:00:00Z',
    lastUsedAt: null,
    version: 1,
    ownerId: currentUser()?.id ?? 'nobody',
    secret: newSecret(),
    llm: { provider: null, model: null, credentialId: null },
    ...overrides,
  }
  appsDb.apps.push(app)
  return toDto(app)
}

function toDto(app: StoredApp): DeveloperAppDto {
  return {
    id: app.id,
    name: app.name,
    description: app.description,
    websiteUrl: app.websiteUrl,
    clientId: app.clientId,
    status: app.status,
    workflowCount: app.workflowCount,
    createdAt: app.createdAt,
    lastUsedAt: app.lastUsedAt,
    version: app.version,
  }
}

/** A trimmed optional text, or null when blank (as the API stores it). */
const blankToNull = (value: string | null | undefined): string | null => {
  const trimmed = value?.trim() ?? ''
  return trimmed === '' ? null : trimmed
}

const toDetail = (app: StoredApp): DeveloperAppDetailDto => ({ ...toDto(app), endpoints: appEndpoints })

/** The signed-in user's app (or any app for an admin when `adminMay`: read, disable, enable), else a 404 (another
 * user's app looks the same as none, §2). */
export function ownApp(id: unknown, adminMay = false): StoredApp | Response {
  const user = currentUser()
  const app = appsDb.apps.find((a) => a.id === id && (a.ownerId === user?.id || (adminMay && user?.systemRole === 'admin')))
  return app ?? problem(404, 'NOT_FOUND', 'The app was not found.')
}

const websiteOk = (url: string | null | undefined) => !url || /^https?:\/\/[^/\s]+/.test(url)

function validate(name: string | null | undefined, websiteUrl: string | null | undefined): Response | null {
  const errors: Record<string, string[]> = {}
  if (!name?.trim()) errors.name = ['An app name is required.']
  if (!websiteOk(websiteUrl)) errors.websiteUrl = ['The website must be an absolute http or https URL of at most 2000 characters.']
  return Object.keys(errors).length > 0 ? problem(400, 'VALIDATION', 'The app is invalid.', { errors }) : null
}

const nameTaken = (ownerId: string, name: string, exceptId?: string) =>
  appsDb.apps.some((a) => a.ownerId === ownerId && a.id !== exceptId && a.name.toLowerCase() === name.trim().toLowerCase())

const conflictName = () => problem(409, 'CONFLICT', 'You already have an app with this name.', { errors: { name: ['You already have an app with this name.'] } })

const browserSessionOnly = () => (appsDb.viaPat ? problem(403, 'FORBIDDEN', "You don't have permission to do that.") : null)

/** FR-472–FR-475: `/api/apps…` as the API answers it. */
export const appHandlers = [
  http.get('*/api/apps', () => {
    const user = currentUser()
    if (!user) return unauthenticated()
    return HttpResponse.json<DeveloperAppDto[]>(
      appsDb.apps.filter((a) => a.ownerId === user.id).toReversed().map(toDto),
    )
  }),

  http.post('*/api/apps/initial-access-tokens', ({ request }) => {
    const user = currentUser()
    if (!user) return unauthenticated()
    const refused = browserSessionOnly() ?? antiforgeryFailure(request)
    if (refused) return refused
    const live = appsDb.initialAccessTokens.get(user.id) ?? 0
    if (live >= 5) {
      return problem(409, 'LIMIT_EXCEEDED', 'You can have at most 5 unexpired initial access tokens.', { reason: 'initialAccessTokens' })
    }
    appsDb.initialAccessTokens.set(user.id, live + 1)
    return HttpResponse.json<Schemas['CreatedInitialAccessTokenDto']>(
      {
        id: nextId(),
        token: `tevrin_iat_${String(live + 1).padStart(43, 'B')}`,
        expiresAt: '2026-12-06T11:00:00Z',
        registrationEndpoint: appEndpoints.registrationEndpoint,
      },
      { status: 201 },
    )
  }),

  http.post('*/api/apps', async ({ request }) => {
    const user = currentUser()
    if (!user) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const body = (await request.json()) as Schemas['CreateDeveloperAppRequest']
    const invalid = validate(body.name, body.websiteUrl)
    if (invalid) return invalid
    if (appsDb.apps.filter((a) => a.ownerId === user.id).length >= 20) {
      return problem(409, 'LIMIT_EXCEEDED', 'You can have at most 20 apps.', { reason: 'apps' })
    }
    if (nameTaken(user.id, body.name)) return conflictName()
    const dto = seedApp({
      name: body.name.trim(),
      description: blankToNull(body.description),
      websiteUrl: blankToNull(body.websiteUrl),
      ownerId: user.id,
    })
    const stored = appsDb.apps.find((a) => a.id === dto.id)
    if (!stored) return problem(404, 'NOT_FOUND', 'The app was not found.')
    return HttpResponse.json<Schemas['CreatedDeveloperAppDto']>({ app: toDetail(stored), clientSecret: stored.secret }, { status: 201 })
  }),

  http.get('*/api/apps/:appId', ({ params }) => {
    if (!currentUser()) return unauthenticated()
    const app = ownApp(params.appId, true)
    return app instanceof Response ? app : HttpResponse.json<DeveloperAppDetailDto>(toDetail(app))
  }),

  http.patch('*/api/apps/:appId', async ({ request, params }) => {
    const user = currentUser()
    if (!user) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    const body = (await request.json()) as Schemas['UpdateDeveloperAppRequest']
    const name = body.name ?? app.name
    const websiteUrl = body.websiteUrl ?? app.websiteUrl
    const invalid = validate(name, websiteUrl)
    if (invalid) return invalid
    if (nameTaken(app.ownerId, name, app.id)) return conflictName()
    if (body.version !== app.version) return problem(409, 'CONFLICT', 'The app was changed since you loaded it. Reload and try again.')
    app.name = name.trim()
    app.description = body.description === undefined || body.description === null ? app.description : blankToNull(body.description)
    app.websiteUrl = blankToNull(websiteUrl)
    app.version += 1
    return HttpResponse.json<DeveloperAppDetailDto>(toDetail(app))
  }),

  http.delete('*/api/apps/:appId', ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    appsDb.apps = appsDb.apps.filter((a) => a.id !== app.id)
    return new HttpResponse(null, { status: 204 })
  }),

  http.post('*/api/apps/:appId/secret', ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = browserSessionOnly() ?? antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    app.secret = newSecret()
    return HttpResponse.json<Schemas['DeveloperAppSecretDto']>({ clientId: app.clientId, clientSecret: app.secret })
  }),

  ...(['disable', 'enable'] as const).map((action) =>
    http.post(`*/api/apps/:appId/${action}`, ({ request, params }) => {
      if (!currentUser()) return unauthenticated()
      const refused = browserSessionOnly() ?? antiforgeryFailure(request)
      if (refused) return refused
      const app = ownApp(params.appId, true)
      if (app instanceof Response) return app
      const status = action === 'disable' ? 'disabled' : 'active'
      if (app.status !== status) {
        app.status = status
        app.version += 1
      }
      return HttpResponse.json<DeveloperAppDetailDto>(toDetail(app))
    }),
  ),
]
