'use client'

import { EngineRunsPage } from '../../../../../../features/engine-projects/project/engine-runs-page'
import { useParams } from '../../../../../../lib/navigation'

/** /engine/:id/runs/:runId (FR-446): one run; an unknown run says "Run not found". */
export default function EngineRunRoute() {
  const { runId } = useParams<{ runId: string }>()
  return <EngineRunsPage runId={runId} />
}
