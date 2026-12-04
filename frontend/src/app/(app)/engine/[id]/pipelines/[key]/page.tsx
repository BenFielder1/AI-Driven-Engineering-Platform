'use client'

import { PipelinePage } from '../../../../../../features/pack-builder/pipelines/pipelines-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/pipelines/:key (FR-459): one pipeline, edited as YAML until the canvas (M92). */
export default function PipelineRoute() {
  const { key } = useParams<{ key: string }>()
  return <PipelinePage componentKey={key} />
}
