import { http, HttpResponse } from 'msw'

import type { Schemas } from '../../api/client'
import { appsDb, ownApp, type StoredApp } from './apps'
import { antiforgeryFailure, currentUser, unauthenticated } from './auth'
import { connectionsDb } from './connections'
import { isLlmProviderEnabled, llmProviderUnavailable } from './llm'
import { keyedProviders } from '../../features/projects/llm-provider-labels'
import { problem } from './problem'

type Binding = Schemas['AppLlmBindingDto']
type LlmProvider = Schemas['LlmProvider']

/**
 * 1.0.0 M103 (FR-497, §4.115): `GET`/`PUT /api/apps/{appId}/llm` as AppLlmBindings and AppLlmBindingRules answer them.
 * A keyed provider (Anthropic, OpenAI) needs one of the owner's own connections for it; all three fields null clears
 * the binding; a provider turned off on this server is 400 LLM_PROVIDER_UNAVAILABLE.
 */

const keyed = (p: LlmProvider) => keyedProviders.some((k) => k === p)

const invalid = (field: string, message: string) => problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors: { [field]: [message] } })

/** Seeds the app's binding as its owner saved it (no checks: e.g. a connection deleted since). */
export function seedAppLlm(appId: string, llm: Schemas['SetAppLlmBindingRequest']) {
  const app = appsDb.apps.find((a) => a.id === appId)
  if (app) {
    app.llm = llm
  }
}

function toBinding(app: StoredApp): Binding {
  const { provider, model, credentialId } = app.llm
  const found = connectionsDb.credentials.find((x) => x.id === credentialId)
  const mine = found?.userId === app.ownerId ? found : undefined
  const usable =
    provider !== null && model !== null && model.trim() !== '' && (!keyed(provider) || mine?.provider === provider)
  return {
    provider,
    model,
    credentialId,
    credentialLabel: mine?.label ?? null,
    credentialLast4: mine?.last4 ?? null,
    usable,
    problem: usable ? null : provider === null ? 'This app has no LLM binding.' : "This app's LLM binding has no usable connection.",
  }
}

function check(app: StoredApp, body: Schemas['SetAppLlmBindingRequest']): Response | Schemas['SetAppLlmBindingRequest'] {
  const { provider, model, credentialId } = body
  if (provider === null && model === null && credentialId === null) {
    return body
  }
  if (provider === null) return invalid('provider', 'provider is required.')
  if (!isLlmProviderEnabled(provider)) return llmProviderUnavailable()
  if (!model?.trim() || model.trim().length > 200) return invalid('model', 'model is required (at most 200 characters).')
  if (!keyed(provider)) {
    return credentialId === null ? { provider, model: model.trim(), credentialId: null } : invalid('credentialId', 'This provider needs no connection.')
  }
  if (credentialId === null) return invalid('credentialId', 'Choose one of your connections for this provider.')
  const c = connectionsDb.credentials.find((x) => x.id === credentialId)
  if (!c) return problem(404, 'NOT_FOUND', 'The connection was not found.', { errors: { credentialId: ['The connection was not found.'] } })
  if (c.userId !== app.ownerId) return problem(403, 'CREDENTIAL_NOT_OWNER', 'You can only bind your own connections.')
  return c.provider === provider ? { provider, model: model.trim(), credentialId } : invalid('credentialId', 'That connection is for another provider.')
}

export const appLlmHandlers = [
  http.get('*/api/apps/:appId/llm', ({ params }) => {
    if (!currentUser()) return unauthenticated()
    const app = ownApp(params.appId)
    return app instanceof Response ? app : HttpResponse.json<Binding>(toBinding(app))
  }),

  http.put('*/api/apps/:appId/llm', async ({ request, params }) => {
    if (!currentUser()) return unauthenticated()
    const refused = antiforgeryFailure(request)
    if (refused) return refused
    const app = ownApp(params.appId)
    if (app instanceof Response) return app
    const body = (await request.json()) as Schemas['SetAppLlmBindingRequest']
    appsDb.llmBodies.push(body)
    const checked = check(app, body)
    if (checked instanceof Response) return checked
    app.llm = checked
    app.version += 1
    return HttpResponse.json<Binding>(toBinding(app))
  }),
]
