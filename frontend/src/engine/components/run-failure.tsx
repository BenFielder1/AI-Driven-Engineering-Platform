import type { ReactNode } from 'react'

import { FailureCallout } from '../../components/shared/failure-callout'
import { Button } from '../../components/ui/button'
import { nextStepForCode } from '../../lib/errors'
import { useWholeRunTimeline } from '../api/hooks'
import type { PipelineDefinition, PipelineRun } from '../api/types'
import { useStageFocus } from '../canvas/stage-focus'
import type { DefinitionLabels } from '../labels'
import { stageErrorText } from '../timeline-text'
import { lastFailedEntry, stageAgentKey, stageFailureFacts } from './timeline-model'

/**
 * FR-571: a failed run's callout on its page: what happened (the failed stage's error copy, or that the run failed at
 * its stage), what Tevrin did (the attempts in that stage entry, and that it stopped the run there), and what you can do
 * (the code's line, else `restart`, and the actions this page has: showing the stage's timeline entries, and `actions`).
 * Renders nothing unless the run failed. It reads the whole timeline (its own query, bounded) so the count is the stage's
 * latest failed entry's, of the stage's own agent only, and is left out when the timeline is too long to load whole.
 */
export function RunFailure({
  run,
  labels,
  definition,
  restart,
  actions,
}: {
  run: PipelineRun
  labels: DefinitionLabels
  definition: PipelineDefinition | undefined
  /** How a new run starts here ("Start a new run with Start run."). */
  restart: string
  actions?: ReactNode
}) {
  const timeline = useWholeRunTimeline(run.id, run.status === 'failed')
  const focus = useStageFocus()
  if (run.status !== 'failed') {
    return null
  }
  const items = timeline.data?.items ?? []
  const index = lastFailedEntry(items, run.currentStage)
  const stage = run.currentStageTitle ?? labels.stage(run.currentStage)
  const error = index >= 0 ? stageErrorText(items[index]?.error) : undefined
  const facts =
    index >= 0
      ? stageFailureFacts(items, index, run, labels, {
          agentKey: stageAgentKey(definition, run.currentStage),
          complete: timeline.data?.complete ?? false,
        })
      : null
  const did = facts?.did ?? `Stopped the run at “${stage}”.`
  const step = nextStepForCode(facts?.code)
  return (
    <FailureCallout
      role="group"
      label="Run failure"
      testId="run-failure"
      title={`The run failed at “${stage}”`}
      happened={error?.message ?? `“${stage}” didn’t finish, so the run ended as failed.`}
      detail={error?.detail}
      did={did}
      canDo={step ?? restart}
      actions={
        <>
          <Button
            variant="secondary"
            className="min-h-8 py-1"
            onClick={() => {
              focus.focusStage(run.currentStage)
            }}
          >
            Show this stage’s timeline
          </Button>
          {actions}
        </>
      }
    />
  )
}
