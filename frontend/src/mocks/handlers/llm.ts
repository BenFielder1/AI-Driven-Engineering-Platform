import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { currentUser, unauthenticated } from './auth'
import { connectionsDb } from './connections'
import { llmProviderValues } from '../../features/projects/llm-provider-labels'
import { connectionModelsFor, defaultCatalogs, defaultModels } from './llm-catalog'
import { problem } from './problem'

type LlmProvider = Schemas['LlmProvider']
type LlmProviderDto = Schemas['LlmProviderDto']
type ConnectionModel = Schemas['LlmConnectionModelDto']

/** Server order (FR-158, FR-598: `LlmProviderKeys.DisplayOrder`). */
export const llmProviderOrder: readonly LlmProvider[] = llmProviderValues

const keyless = (p: LlmProvider) => p === 'ollama' || p === 'fake'

/** In-memory LLM provider config for tests (reset after each test by src/test/setup.ts). */
export const llmDb = {
  /** FR-157: `Llm:Providers:<P>:Enabled` (all four by default, as in the dev loop and CI). */
  enabled: new Set<LlmProvider>(llmProviderOrder),
  catalogs: defaultCatalogs(),
  /** `Llm:DefaultProvider` (appsettings.json: anthropic; CI sets fake). */
  defaultProvider: 'anthropic' as LlmProvider,
  /** FR-603: a connection's model list, by connection id (default: `connectionModelsFor` its provider). */
  connectionModels: new Map<string, ConnectionModel[]>(),
  /** FR-603: connection ids whose provider rejects the key (409) or can't be reached (503). */
  modelsFailure: new Map<string, 'invalid' | 'unavailable'>(),
  /** FR-603: how many times each connection's list was asked for, by anyone (the picker keeps it an hour). */
  modelRequests: new Map<string, number>(),
  /**
   * FR-610: whether a start also checks the project's default provider (the API always does). Off by default because
   * most tests start runs on an unbound Anthropic default; FR-610 tests turn it on.
   */
  checkDefaultProvider: false,
}

export function resetLlmDb() {
  llmDb.enabled = new Set(llmProviderOrder)
  llmDb.catalogs = defaultCatalogs()
  llmDb.defaultProvider = 'anthropic'
  llmDb.connectionModels = new Map()
  llmDb.modelsFailure = new Map()
  llmDb.modelRequests = new Map()
  llmDb.checkDefaultProvider = false
}

/** FR-603: the models a connection's key lists (tests override per connection). */
export function setConnectionModels(connectionId: string, models: ConnectionModel[]) {
  llmDb.connectionModels.set(connectionId, models)
}

/** FR-157: turns providers off on this "server". */
export function disableLlmProviders(...providers: LlmProvider[]) {
  for (const p of providers) {
    llmDb.enabled.delete(p)
  }
}

export const isLlmProviderEnabled = (p: LlmProvider) => llmDb.enabled.has(p)

/** §4.24 `LlmProviderRules.Available`: `null` for a disabled provider. */
function availability(provider: LlmProvider, userId: string): Pick<LlmProviderDto, 'usable' | 'reason'> | null {
  if (!llmDb.enabled.has(provider)) {
    return null
  }
  if (keyless(provider)) {
    return { usable: true, reason: 'keyless' }
  }
  const policy = connectionsDb.policy
  if (policy.allowSystemKeys && policy.systemKeyProviders.includes(provider)) {
    return { usable: true, reason: 'system_key' }
  }
  return connectionsDb.credentials.some((c) => c.userId === userId && c.provider === provider)
    ? { usable: true, reason: 'own_connection' }
    : { usable: false, reason: 'needs_connection' }
}

/** GET /api/llm/providers body for `userId` (FR-158). */
export function llmProvidersFor(userId: string): LlmProviderDto[] {
  const list = llmProviderOrder.flatMap((provider) => {
    const a = availability(provider, userId)
    if (!a) {
      return []
    }
    return [
      {
        provider,
        ...a,
        defaultModel: defaultModels[provider],
        connections: connectionsDb.credentials
          .filter((c) => c.userId === userId && c.provider === provider)
          .map((c) => ({ id: c.id, label: c.label, last4: c.last4 })),
        catalog: llmDb.catalogs[provider],
        isDefault: false,
      },
    ]
  })
  // §4.24 DefaultForNewProject: the configured default if usable, else the first usable one in order, else none.
  const chosen = list.find((p) => p.usable && p.provider === llmDb.defaultProvider) ?? list.find((p) => p.usable)
  return list.map((p) => ({ ...p, isDefault: p === chosen }))
}

const unavailable = () =>
  problem(400, 'LLM_PROVIDER_UNAVAILABLE', "This AI provider isn't available here. Choose another provider or add a connection.")

/**
 * FR-159: checks `POST /api/projects` `llm` for `userId` as the API does: the provider enabled and usable
 * (LLM_PROVIDER_UNAVAILABLE), the credential the caller's own (404 / 403 CREDENTIAL_NOT_OWNER), a model id.
 * Returns the error response, or `null` when the choice is fine.
 */
export function checkCreateLlm(llm: Schemas['CreateProjectLlmRequest'], userId: string): Response | null {
  const a = availability(llm.provider, userId)
  if (!a?.usable) {
    return unavailable()
  }
  if (!llm.defaultModel.trim()) {
    return problem(400, 'VALIDATION', 'One or more validation errors occurred.', {
      errors: { 'llm.defaultModel': ['The default model is required.'] },
    })
  }
  if (llm.credentialId) {
    const c = connectionsDb.credentials.find((x) => x.id === llm.credentialId)
    const key = { errors: { 'llm.credentialId': ['The connection was not found, or is not yours.'] } }
    if (!c) {
      return problem(404, 'NOT_FOUND', 'The connection was not found.', key)
    }
    if (c.userId !== userId) {
      return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connection.', key)
    }
  }
  return null
}

/** FR-157: PATCH …/settings/llm refuses a disabled provider. */
export const llmProviderUnavailable = unavailable

export const llmHandlers = [
  // FR-603: the models one of the caller's connections can use; 404 for someone else's, 409/503 as the provider answers.
  http.get('*/api/me/connections/llm/:id/models', ({ params }) => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    const id = String(params.id)
    llmDb.modelRequests.set(id, (llmDb.modelRequests.get(id) ?? 0) + 1)
    const credential = connectionsDb.credentials.find((c) => c.id === id && c.userId === user.id)
    if (!credential) {
      return problem(404, 'NOT_FOUND', 'The connection was not found.')
    }
    const failure = llmDb.modelsFailure.get(id)
    if (failure === 'invalid') {
      return problem(409, 'CREDENTIAL_INVALID', 'The provider rejected the key.')
    }
    if (failure === 'unavailable' || !llmDb.enabled.has(credential.provider)) {
      return problem(503, 'LLM_PROVIDER_UNAVAILABLE', 'The provider could not be reached.')
    }
    return HttpResponse.json<Schemas['LlmConnectionModelsDto']>({
      connectionId: id,
      provider: credential.provider,
      models: llmDb.connectionModels.get(id) ?? connectionModelsFor(credential.provider),
      fetchedAt: new Date().toISOString(),
      catalogCheckedOn: '2026-12-17',
    })
  }),

  http.get('*/api/llm/providers', () => {
    const user = currentUser()
    if (!user) {
      return unauthenticated()
    }
    return HttpResponse.json<LlmProviderDto[]>(llmProvidersFor(user.id))
  }),
]
