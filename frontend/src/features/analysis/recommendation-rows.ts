import type { StackCatalog } from '../stack/stack-api'
import { optionName, type StackSelection } from '../stack/stack-model'
import type { StackAdvice, StackAdviceLayer } from './analysis-api'
import { editableLayers, hostChoices, profileLayerLabels, profileLayers, selectionOfProfile, type StackProfileDocument, type StackProfileLayer } from './stack-profile-format'

/** FR-644: the version control layer is the repository's; nobody recommends or changes it. */
export const VCS_LAYER = 'vcs'

/** The element id of a layer's heading in the recommendation, to come back to it from Connections. */
export const recommendedLayerId = (layer: string) => `recommended-layer-${layer}`

/** What the profile editor shows next to a layer or host (FR-644): the recommended option and why. */
export type RecommendedOptions = Readonly<Record<string, { label: string; reason: string | null }>>

export function recommendedOptions(advice: StackAdvice | null | undefined): RecommendedOptions {
  return Object.fromEntries(
    (advice?.layers ?? []).flatMap((l) =>
      // The reason is about the profile's option, so it's only the recommended one's until a person changes the layer.
      l.recommendedLabel === null ? [] : [[l.layer, { label: l.recommendedLabel, reason: l.changed ? null : l.reason }]],
    ),
  )
}

/** The rows of a profile a person filled in without any recommendation (the Stack Advisor failed): its choices only. */
export function rowsOfProfile(doc: StackProfileDocument, catalog: StackCatalog | undefined): StackAdviceLayer[] {
  const selection: StackSelection = selectionOfProfile(doc)
  return [...profileLayers, ...hostChoices].map((layer) => {
    const option = selection[layer] || null
    return {
      layer,
      layerLabel: catalog?.choices.find((c) => c.id === layer)?.name ?? (layer in profileLayerLabels ? profileLayerLabels[layer as keyof typeof profileLayerLabels] : layer),
      option,
      label: option === null ? null : optionName(catalog, layer, option),
      recommendedOption: null,
      recommendedLabel: null,
      changed: false,
      reason: null,
      alternatives: [],
      connection: 'not_needed',
      provider: null,
    }
  })
}

const undecided = (overrides: Partial<StackProfileLayer> = {}): StackProfileLayer => ({
  option: null,
  path: null,
  mode: null,
  status: 'unknown',
  confidence: null,
  technology: null,
  evidence: [],
  candidates: [],
  ...overrides,
})

/**
 * FR-644: an empty profile for "Choose the stack" when the Stack Advisor left none. An undecided layer needs a question
 * (§4.27); the server sets the version control layer from the repository's host.
 */
export function blankProfile(): StackProfileDocument {
  return {
    schemaVersion: 1,
    baseCommitSha: null,
    generalist: false,
    structure: [],
    questions: editableLayers.map((layer) => ({ layer, text: `Which ${profileLayerLabels[layer].toLowerCase()} should the project use?` })),
    layers: { frontend: undecided(), backend: undecided(), data: undecided(), vcs: undecided({ option: 'vcs-github', status: 'fixed' }) },
    hosts: { frontendHost: null, backendHost: null, databaseHost: null, local: null, originModel: null, separateParts: [], detected: [] },
  }
}
