'use client'

import { TemplatePage } from '../../../../../../features/pack-builder/templates/templates-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/templates/:key (FR-454): one artefact template's editor. */
export default function TemplateRoute() {
  const { key } = useParams<{ key: string }>()
  return <TemplatePage componentKey={key} />
}
