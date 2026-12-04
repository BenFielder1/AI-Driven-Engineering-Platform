'use client'

import { ToolPage } from '../../../../../../features/pack-builder/tools/tools-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/tools/:key (FR-455, FR-457): one HTTP tool's editor and its test call. */
export default function ToolRoute() {
  const { key } = useParams<{ key: string }>()
  return <ToolPage componentKey={key} />
}
