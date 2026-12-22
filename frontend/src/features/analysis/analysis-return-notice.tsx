import { useSyncExternalStore } from 'react'

import { Alert } from '../../components/ui/alert'
import { Link } from '../../lib/navigation'
import { parseAnalysisReturn, readAnalysisReturnText } from './analysis-return'

const noSubscription = () => () => undefined

/** FR-644: on Connections, the way back to the stack recommendation that needs a connection. */
export function AnalysisReturnNotice() {
  const back = parseAnalysisReturn(useSyncExternalStore(noSubscription, readAnalysisReturnText, () => null))
  if (!back) {
    return null
  }
  return (
    <Alert tone="info" title="You were agreeing a stack">
      <p className="break-words">Add the connection you need, then go back to {back.projectName}. The recommendation is kept.</p>
      <p className="mt-2">
        <Link to="/build/$projectId/analysis" params={{ projectId: back.projectId }} className="inline-block min-h-6 text-primary underline">
          Back to the stack recommendation
        </Link>
      </p>
    </Alert>
  )
}
