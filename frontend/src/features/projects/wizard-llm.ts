import type { Schemas } from '../../api/client'
import type { LlmProviderOption } from '../connections/connections-api'
import { agentKeys, llmProviderLabels } from './labels'
import { wizardAgentModelFields, wizardAgentProviderFields, wizardAgentWireKeys, type WizardValues } from './schemas'

/** FR-159: the AI model section's field ids (error-summary link targets). */
export const llmFieldIds = {
  llmProvider: 'project-llm-provider',
  llmCredentialId: 'project-llm-connection',
  llmDefaultModel: 'project-llm-default-model',
  llmModelIdeaRefinement: 'project-llm-agent-ideaRefinement-model',
  llmModelSpecGenerator: 'project-llm-agent-specGenerator-model',
  llmModelPlanGenerator: 'project-llm-agent-planGenerator-model',
  llmModelCodeGenerator: 'project-llm-agent-codeGenerator-model',
  llmModelCodeReview: 'project-llm-agent-codeReview-model',
  llmModelStackAnalyst: 'project-llm-agent-stackAnalyst-model',
  llmModelStackAdvisor: 'project-llm-agent-stackAdvisor-model',
  // FR-607: each agent's provider ('' = Use project default); its model field above.
  llmAgentProviderIdeaRefinement: 'project-llm-agent-ideaRefinement-provider',
  llmAgentProviderSpecGenerator: 'project-llm-agent-specGenerator-provider',
  llmAgentProviderPlanGenerator: 'project-llm-agent-planGenerator-provider',
  llmAgentProviderCodeGenerator: 'project-llm-agent-codeGenerator-provider',
  llmAgentProviderCodeReview: 'project-llm-agent-codeReview-provider',
  llmAgentProviderStackAnalyst: 'project-llm-agent-stackAnalyst-provider',
  llmAgentProviderStackAdvisor: 'project-llm-agent-stackAdvisor-provider',
} as const

type LlmField = keyof typeof llmFieldIds

export const llmFields = Object.keys(llmFieldIds) as LlmField[]

/**
 * FR-159: the connection picker shows when the provider needs a key that the server doesn't supply (not `system_key`,
 * not `keyless`) and the user has connections for it.
 */
export const showsConnectionPicker = (p: LlmProviderOption) =>
  p.connections.length > 0 && p.reason !== 'system_key' && p.reason !== 'keyless'

/**
 * FR-603: the connection whose key lists the models in the pickers: the chosen one of the user's own connections, when
 * the provider uses it (not a system key or a keyless provider). `null`: the pickers show the provider's catalog.
 */
export const modelsConnectionId = (p: LlmProviderOption, credentialId: string): string | null =>
  showsConnectionPicker(p) && p.connections.some((c) => c.id === credentialId) ? credentialId : null

/**
 * FR-159, SPEC §7: the preselected provider is the one the server marks `isDefault` (its DefaultForNewProject rule for
 * this user). An unusable provider is never preselected: `undefined` when none is the usable default, so the user chooses.
 */
export function defaultLlmProvider(providers: readonly LlmProviderOption[]): LlmProviderOption | undefined {
  return providers.find((p) => p.isDefault && p.usable)
}

/** The model a provider starts with: its recommended catalog model, else its system default model. */
export const initialModel = (p: LlmProviderOption) => p.catalog.find((m) => m.recommended)?.id ?? p.defaultModel

/**
 * The default's values after choosing `p`: its initial model and its first connection when the picker shows. The
 * agents' own choices name their provider, so they stay (FR-607).
 */
export function llmValuesFor(p: LlmProviderOption): Pick<WizardValues, 'llmProvider' | 'llmCredentialId' | 'llmDefaultModel'> {
  return {
    llmProvider: p.provider,
    llmCredentialId: showsConnectionPicker(p) ? (p.connections[0]?.id ?? '') : '',
    llmDefaultModel: initialModel(p),
  }
}

/**
 * FR-603, FR-607: the connection whose key lists an agent's models on `provider`: the chosen one for the default
 * provider, else the user's newest connection for it (the one the project binds), when the provider uses it.
 */
export function agentModelsConnectionId(options: readonly LlmProviderOption[], v: Pick<WizardValues, 'llmProvider' | 'llmCredentialId'>, provider: LlmProviderOption['provider']): string | null {
  const option = options.find((p) => p.provider === provider)
  if (!option) {
    return null
  }
  return provider === v.llmProvider ? modelsConnectionId(option, v.llmCredentialId) : showsConnectionPicker(option) ? (option.connections[0]?.id ?? null) : null
}

/** Why a provider can or can't be used, as the radio's description says it. */
export function providerReasonText(p: LlmProviderOption): string {
  const name = llmProviderLabels[p.provider]
  switch (p.reason) {
    case 'system_key':
      return `Uses this server's ${name} key.`
    case 'own_connection':
      return p.connections.length === 1 ? 'Uses your connection.' : `Uses one of your ${String(p.connections.length)} connections.`
    case 'keyless':
      return 'No key needed.'
    case 'needs_connection':
      return `Needs a connection: add your ${name} API key in Connections to use it.`
  }
}

/**
 * FR-159, FR-607: the `llm` of the create request: the credential only when one was picked, and `agents` only for the
 * agents given a provider and model of their own (every other agent uses the project default, FR-606).
 */
export function toLlmRequest(v: WizardValues): Schemas['CreateProjectLlmRequest'] | null {
  if (!v.llmProvider) {
    return null
  }
  const agents: Record<string, Schemas['AgentLlmChoiceDto']> = {}
  for (const agent of agentKeys) {
    const provider = v[wizardAgentProviderFields[agent]]
    const model = v[wizardAgentModelFields[agent]].trim()
    if (provider !== '' && model) {
      agents[wizardAgentWireKeys[agent]] = { provider, model }
    }
  }
  return {
    provider: v.llmProvider,
    defaultModel: v.llmDefaultModel.trim(),
    ...(v.llmCredentialId ? { credentialId: v.llmCredentialId } : {}),
    ...(Object.keys(agents).length > 0 ? { agents } : {}),
  }
}
