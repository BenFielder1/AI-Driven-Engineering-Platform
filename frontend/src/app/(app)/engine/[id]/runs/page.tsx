'use client'

import { EngineRunsPage } from '../../../../../features/engine-projects/project/engine-runs-page'

/** /engine/:id/runs (FR-446): the newest run. */
export default function EngineRunsRoute() {
  return <EngineRunsPage runId={undefined} />
}
