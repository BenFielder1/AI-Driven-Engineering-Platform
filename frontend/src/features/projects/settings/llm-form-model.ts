import { z } from 'zod'

import type { Schemas } from '../../../api/client'
import type { FieldErrors } from 'react-hook-form'
import type { SummaryError } from '../../../components/ui/alert'
import { agentLabel } from '../agent-llm-choice'
import { keyedProviders, llmProviderValues } from '../llm-provider-labels'
import type { LlmSettings } from '../projects-api'
import { limits } from '../schemas'

type LlmProvider = Schemas['LlmProvider']

export const isKeyed = (p: LlmProvider | '') => keyedProviders.some((k) => k === p)

/** FR-157: the project's provider is turned off on this server (absent from `providers[]`). */
export const providerTurnedOff = (llm: LlmSettings) => !llm.providers.some((p) => p.provider === llm.provider)

export const TURNED_OFF = 'This provider is turned off on this server. Choose another provider.'

const model = z.string().max(limits.modelMax, { error: `Model ids are at most ${String(limits.modelMax)} characters.` })

const agentChoice = z.object({ provider: z.enum([...llmProviderValues, '']), model })

export const llmSchema = z
  .object({
    /** '' when the project's provider is turned off on this server (FR-157): the Owner must choose another. */
    provider: z
      .enum([...llmProviderValues, ''])
      .refine((v) => v.length > 0, { error: 'Choose another provider: the current one is turned off on this server.' }),
    defaultModel: model.refine((v) => v.trim() !== '', { error: 'Enter the default model id.' }),
    /** The default provider's bound connection id, or '' for none. */
    credentialId: z.string(),
    /** FR-607: each Build agent's choice by key (provider '' = Use project default). */
    agents: z.record(z.string(), agentChoice),
    /** FR-607: the connection bound for each other provider in use, by provider ('' or absent = none chosen). */
    connections: z.record(z.string(), z.string().optional()),
  })
  .superRefine((v, ctx) => {
    for (const [agent, c] of Object.entries(v.agents)) {
      if (c.provider !== '' && c.model.trim() === '') {
        ctx.addIssue({ code: 'custom', path: ['agents', agent, 'model'], message: `Choose a model for ${agentLabel(agent)}.` })
      }
    }
  })

export type LlmValues = z.infer<typeof llmSchema>

export const fieldIds = {
  provider: 'llm-provider',
  defaultModel: 'llm-default-model',
  credentialId: 'llm-connection',
} as const

/** The ids of an agent's fields (error-summary targets). */
export const agentFieldPrefix = (agent: string) => `llm-agent-${agent}`

/** The id of another provider's connection select. */
export const connectionFieldId = (provider: string) => `llm-connection-${provider}`

export const toValues = (s: LlmSettings): LlmValues => ({
  provider: providerTurnedOff(s) ? '' : s.provider,
  defaultModel: s.defaultModel,
  credentialId: s.binding?.credentialId ?? '',
  agents: Object.fromEntries(
    s.agentKeys.map((agent) => {
      const c = s.agents[agent]
      return [agent, c ? { provider: c.provider, model: c.model } : { provider: '' as const, model: '' }]
    }),
  ),
  connections: Object.fromEntries(s.connections.filter((c) => !c.isDefault).map((c) => [c.provider, c.binding?.credentialId ?? ''])),
})

/** FR-607: the agents' own choices to send (`agents` replaces them all); agents on the project default are left out. */
export function agentsRequest(v: LlmValues): Record<string, Schemas['AgentLlmChoiceDto']> {
  return Object.fromEntries(
    Object.entries(v.agents).flatMap(([agent, c]) => (c.provider === '' ? [] : [[agent, { provider: c.provider, model: c.model.trim() }]])),
  )
}

/**
 * FR-607: the other providers' connections whose choice changed (`credentialId: null` unbinds). The default provider's
 * binding goes in `credentialId`, as before.
 */
export function connectionsRequest(v: LlmValues, initial: LlmValues, provider: LlmProvider): Schemas['LlmConnectionInput'][] {
  return Object.entries(v.connections).flatMap(([p, id = '']) =>
    p === provider || !isKeyed(p as LlmProvider) || id === (initial.connections[p] ?? '')
      ? []
      : [{ provider: p as LlmProvider, credentialId: id === '' ? null : id }],
  )
}

/** The agents' field errors as error-summary entries, in the agents' order. */
export function agentErrorSummary(errors: FieldErrors<LlmValues>, agentKeys: readonly string[]): SummaryError[] {
  return agentKeys.flatMap((agent) => {
    const e = errors.agents?.[agent]
    return (['provider', 'model'] as const).flatMap((field) => {
      const message = e?.[field]?.message
      return typeof message === 'string' && message ? [{ fieldId: `${agentFieldPrefix(agent)}-${field}`, message }] : []
    })
  })
}
