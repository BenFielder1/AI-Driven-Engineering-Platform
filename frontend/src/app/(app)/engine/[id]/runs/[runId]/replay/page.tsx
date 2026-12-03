'use client'

import { EngineReplayPage } from '../../../../../../../features/engine-projects/project/engine-runs-page'
import { useParams } from '../../../../../../../lib/navigation'

/** /engine/:id/runs/:runId/replay (FR-446): step through one run's timeline. */
export default function EngineReplayRoute() {
  const { runId } = useParams<{ runId: string }>()
  return <EngineReplayPage runId={runId} />
}
