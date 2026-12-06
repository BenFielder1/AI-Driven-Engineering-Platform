'use client'

import { RulePage } from '../../../../../../features/pack-builder/rules/rules-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/rules/:key (FR-513, FR-514, FR-520): one rule's editor, its problems and the tester. */
export default function RuleRoute() {
  const { key } = useParams<{ key: string }>()
  return <RulePage componentKey={key} />
}
