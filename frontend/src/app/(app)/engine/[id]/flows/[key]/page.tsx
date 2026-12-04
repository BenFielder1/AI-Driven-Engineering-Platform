'use client'

import { FlowPage } from '../../../../../../features/pack-builder/flows/flows-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/flows/:key (FR-458): one flow's editor. */
export default function FlowRoute() {
  const { key } = useParams<{ key: string }>()
  return <FlowPage componentKey={key} />
}
