import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'

import { api } from '../../api/client'
import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { useRunGates } from '../../engine/api/hooks'
import { engineKeys } from '../../engine/api/keys'
import type { PipelineRun } from '../../engine/api/types'
import { gateStatusLabels, type DefinitionLabels } from '../../engine/labels'
import { Section } from '../../engine/pages/run-states'
import { errorMessage } from '../../lib/errors'
import { formatDateTime } from '../../lib/format'
import { unwrap } from '../projects/projects-api'
import { appRunKeys } from './app-runs-api'

const ENDED: readonly PipelineRun['status'][] = ['completed', 'failed', 'cancelled']

/** FR-333, FR-500: a run can be cancelled until it has ended. */
export const isRunActive = (run: PipelineRun) => !ENDED.includes(run.status)

/**
 * FR-500 (FR-333): Cancel run for the app's owner (the workspace's Owner). Shown only while the run is active; asks first.
 * Afterwards the run's queries and the app's run list refresh, and focus moves to the result message (the button is gone).
 */
export function CancelAppRun({ appId, run }: { appId: string; run: PipelineRun }) {
  const queryClient = useQueryClient()
  const [confirming, setConfirming] = useState(false)
  const [result, setResult] = useState<{ tone: 'success' | 'error'; text: string } | null>(null)
  const resultRef = useRef<HTMLDivElement>(null)
  const cancel = useMutation({
    mutationFn: async () => unwrap(await api.POST('/api/pipeline-runs/{runId}/cancel', { params: { path: { runId: run.id } } })),
    onSettled: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: engineKeys.run(run.id) }),
        queryClient.invalidateQueries({ queryKey: engineKeys.projectRuns(run.projectId) }),
        queryClient.invalidateQueries({ queryKey: appRunKeys.allRuns(appId) }),
        // The run's pending gates are cancelled with it.
        queryClient.invalidateQueries({ queryKey: engineKeys.gateInboxAll() }),
      ]),
  })

  useEffect(() => {
    if (result) {
      resultRef.current?.focus()
    }
  }, [result])

  return (
    <>
      {result && (
        <div ref={resultRef} tabIndex={-1} className="w-full focus:outline-none">
          <Alert tone={result.tone} role={result.tone === 'error' ? 'alert' : 'status'}>
            <p>{result.text}</p>
          </Alert>
        </div>
      )}
      {isRunActive(run) && (
        <Button
          variant="danger"
          onClick={() => {
            setResult(null)
            setConfirming(true)
          }}
        >
          Cancel run
        </Button>
      )}
      <ConfirmDialog
        open={confirming}
        title="Cancel this run?"
        confirmLabel="Cancel run"
        pendingLabel="Cancelling…"
        pending={cancel.isPending}
        destructive
        onConfirm={() => {
          cancel.mutate(undefined, {
            onSuccess: () => {
              setConfirming(false)
              setResult({ tone: 'success', text: 'Run cancelled. Its queued work won’t run, and your app sees it as cancelled.' })
            },
            onError: (error) => {
              setConfirming(false)
              setResult({ tone: 'error', text: errorMessage(error, 'cancelAppRun') })
            },
          })
        }}
        onCancel={() => {
          setConfirming(false)
        }}
      >
        The run stops where it is and its queued work is cancelled. Your app sees it as cancelled. This can’t be undone.
      </ConfirmDialog>
    </>
  )
}

/**
 * FR-494, FR-500: the run's decided gates with who decided them: an app's decision through the consumer API shows its
 * actor (`app:<clientId>`) and the label the app gave (`decidedBy`). Renders nothing until a gate is decided.
 */
export function AppRunGateDecisions({ runId, labels }: { runId: string; labels: DefinitionLabels }) {
  const gates = useRunGates(runId)
  // A cancelled gate wasn't decided: it ended with its run.
  const decided = (gates.data ?? []).filter((g) => g.status === 'approved' || g.status === 'rejected')
  if (decided.length === 0) {
    return null
  }
  return (
    <Section id="app-run-gate-decisions" title="Gate decisions">
      <ul aria-label="Gate decisions" className="flex flex-col divide-y divide-border/60">
        {decided.map((gate) => (
          <li key={gate.id} className="flex flex-col gap-1 py-2 text-sm first:pt-0 last:pb-0" data-testid="app-run-gate-decision">
            <p className="flex flex-wrap items-center gap-2">
              <span className="font-medium">{labels.gate(gate.id, gate.type)}</span>
              <Badge tone={gate.status === 'approved' ? 'success' : 'danger'}>
                {gateStatusLabels[gate.status]}
              </Badge>
            </p>
            <p className="text-muted-foreground">
              {gate.decidedByActor ? (
                <>
                  Decided by <code className="font-mono text-foreground break-all">{gate.decidedByActor}</code>
                  {gate.decidedByLabel && (
                    <>
                      {' '}
                      for <span className="text-foreground break-all">{gate.decidedByLabel}</span>
                    </>
                  )}
                </>
              ) : (
                'Decided in Tevrin'
              )}
              {gate.decidedAt && (
                <>
                  {' · '}
                  <time dateTime={gate.decidedAt}>{formatDateTime(gate.decidedAt)}</time>
                </>
              )}
            </p>
            {gate.comment && <p className="whitespace-pre-wrap break-words">{gate.comment}</p>}
          </li>
        ))}
      </ul>
    </Section>
  )
}
