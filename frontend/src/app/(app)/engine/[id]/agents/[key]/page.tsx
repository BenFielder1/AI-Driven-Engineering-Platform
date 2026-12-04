'use client'

import { AgentPage } from '../../../../../../features/pack-builder/agents/agents-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/agents/:key (FR-453): one agent's editor. */
export default function AgentRoute() {
  const { key } = useParams<{ key: string }>()
  return <AgentPage componentKey={key} />
}
