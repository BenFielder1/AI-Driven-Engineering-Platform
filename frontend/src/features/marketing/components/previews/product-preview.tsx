import type { ReactNode } from 'react'

import type { ProductPreview as PreviewKey } from '../../content/product'
import { AppPreview, CanvasPreview, EngineGatePreview, ListingPreview, RulesPreview, RunPreview, ToolsPreview, TriggersPreview } from './engine-previews'
import { ArtifactsPreview, DeploymentsPreview, GatesPreview, RunsPreview } from './list-previews'

const previews: Record<PreviewKey, () => ReactNode> = {
  canvas: () => <CanvasPreview />,
  tools: () => <ToolsPreview />,
  rules: () => <RulesPreview />,
  run: () => <RunPreview />,
  gates: () => <EngineGatePreview />,
  triggers: () => <TriggersPreview />,
  listing: () => <ListingPreview />,
  app: () => <AppPreview />,
  lifecycle: () => <GatesPreview />,
  artifacts: () => <ArtifactsPreview />,
  deployments: () => <DeploymentsPreview />,
  'agent-runs': () => <RunsPreview />,
}

/** FR-220, FR-543: the static preview for a product section, by key (content/product.ts). */
export function ProductPreview({ preview }: { preview: PreviewKey }) {
  return previews[preview]()
}
