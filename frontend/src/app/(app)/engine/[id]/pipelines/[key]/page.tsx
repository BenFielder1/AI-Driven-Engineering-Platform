'use client'

import { PipelinePage } from '../../../../../../features/pack-builder/pipelines/pipelines-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/pipelines/:key (FR-459, FR-461): one pipeline, on the canvas or as YAML. */
export default function PipelineRoute() {
  const { key } = useParams<{ key: string }>()
  return <PipelinePage componentKey={key} />
}
